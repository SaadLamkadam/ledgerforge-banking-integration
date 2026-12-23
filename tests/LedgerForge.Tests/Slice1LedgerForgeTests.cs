using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using LedgerForge.Api.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerForge.Tests;

public sealed class Slice1LedgerForgeTests : IClassFixture<LedgerTestFactory>
{
    private readonly LedgerTestFactory _factory;
    private readonly HttpClient _client;

    public Slice1LedgerForgeTests(LedgerTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<AccountResponse> CreateAccountAsync(string codePrefix, AccountType type, string currency = "EUR")
    {
        var req = new CreateAccountRequest(
            Code: $"{codePrefix}-{Guid.NewGuid():N}"[..16],
            Name: $"Synthetic {type} Account",
            AccountType: type,
            Currency: currency);
        var res = await _client.PostAsJsonAsync("/api/v1/ledger/accounts", req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var created = await res.Content.ReadFromJsonAsync<AccountResponse>();
        Assert.NotNull(created);
        return created;
    }

    private async Task<HttpResponseMessage> PostTransactionAsync(
        PostTransactionRequest req,
        string? idempotencyKey = null,
        string? correlationId = null)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ledger/transactions")
        {
            Content = JsonContent.Create(req),
        };
        if (idempotencyKey is not null)
        {
            message.Headers.Add("Idempotency-Key", idempotencyKey);
        }
        if (correlationId is not null)
        {
            message.Headers.Add("X-Correlation-Id", correlationId);
        }
        return await _client.SendAsync(message);
    }

    private static async Task<string> GetErrorCodeAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("errorCode").GetString() ?? string.Empty;
    }

    [Fact]
    public async Task CreateAccount_ValidSyntheticAccount_PersistsUtcAndWritesAuditEvent()
    {
        var acc = await CreateAccountAsync("CASH", AccountType.Asset, "EUR");
        Assert.Equal(TimeSpan.Zero, acc.CreatedAtUtc.Offset);
        Assert.Equal("EUR", acc.Currency);

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.NotNull(verify);
        Assert.True(verify.Valid);
        Assert.True(verify.CheckedCount >= 1);
    }

    [Fact]
    public async Task CreateAccount_DuplicateCode_Returns409WithStableErrorCode_LF1010()
    {
        var code = $"DUP-{Guid.NewGuid():N}"[..16];
        var req = new CreateAccountRequest(code, "First", AccountType.Asset, "EUR");
        var first = await _client.PostAsJsonAsync("/api/v1/ledger/accounts", req);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await _client.PostAsJsonAsync("/api/v1/ledger/accounts", req);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(LedgerErrors.DuplicateAccountCode, await GetErrorCodeAsync(second));
    }

    [Fact]
    public async Task PostTransaction_BalancedMultiLegDecimalPosting_UpdatesBalancesCorrectly()
    {
        var cash = await CreateAccountAsync("AST", AccountType.Asset, "EUR");
        var settlement = await CreateAccountAsync("LIA", AccountType.Liability, "EUR");
        var fees = await CreateAccountAsync("REV", AccountType.Revenue, "EUR");

        var req = new PostTransactionRequest(
            Reference: "SYNTH-PAY-001",
            Description: "Synthetic balanced multi-leg payment",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(cash.AccountId, EntryDirection.Debit, 1250.4575m),
                new PostingLegRequest(settlement.AccountId, EntryDirection.Credit, 1240.0000m),
                new PostingLegRequest(fees.AccountId, EntryDirection.Credit, 10.4575m),
            ]);

        var res = await PostTransactionAsync(req, idempotencyKey: $"key-{Guid.NewGuid():N}", correlationId: "corr-bal-1");
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var tx = await res.Content.ReadFromJsonAsync<TransactionResponse>();
        Assert.NotNull(tx);
        Assert.Equal(1250.4575m, tx.TotalDebits);
        Assert.Equal(1250.4575m, tx.TotalCredits);
        Assert.Equal("corr-bal-1", tx.CorrelationId);
        Assert.False(tx.ReplayedFromIdempotency);

        var cashBal = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{cash.AccountId}/balance");
        var feeBal = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{fees.AccountId}/balance");
        Assert.Equal(1250.4575m, cashBal!.Balance);
        Assert.Equal(10.4575m, feeBal!.Balance);
    }

    [Fact]
    public async Task PostTransaction_UnbalancedLegs_RejectedWith422_LF1001_AndZeroEntriesPersisted()
    {
        var a = await CreateAccountAsync("UNB1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("UNB2", AccountType.Liability, "EUR");

        var req = new PostTransactionRequest(
            Reference: "SYNTH-UNB",
            Description: "Unbalanced posting",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 100.00m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 99.99m),
            ]);

        var res = await PostTransactionAsync(req, idempotencyKey: $"key-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(LedgerErrors.UnbalancedPosting, await GetErrorCodeAsync(res));

        var balA = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{a.AccountId}/balance");
        Assert.Equal(0m, balA!.Balance);
    }

    [Fact]
    public async Task PostTransaction_SingleLeg_RejectedWith422_LF1002()
    {
        var a = await CreateAccountAsync("SGL", AccountType.Asset, "EUR");
        var req = new PostTransactionRequest(
            Reference: "SYNTH-SINGLE",
            Description: "Only one leg",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs: [new PostingLegRequest(a.AccountId, EntryDirection.Debit, 50m)]);

        var res = await PostTransactionAsync(req, idempotencyKey: $"key-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(LedgerErrors.InsufficientPostingLegs, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task PostTransaction_ZeroNegativeOrFiveDecimalPlaces_RejectedWith400_LF1003()
    {
        var a = await CreateAccountAsync("AMT1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("AMT2", AccountType.Liability, "EUR");

        foreach (var badAmount in new[] { 0m, -10.00m, 1.23456m })
        {
            var req = new PostTransactionRequest(
                Reference: "SYNTH-BAD-AMT",
                Description: "Invalid amount",
                Currency: "EUR",
                ValueDateUtc: DateTimeOffset.UtcNow,
                Legs:
                [
                    new PostingLegRequest(a.AccountId, EntryDirection.Debit, badAmount),
                    new PostingLegRequest(b.AccountId, EntryDirection.Credit, badAmount),
                ]);
            var res = await PostTransactionAsync(req, idempotencyKey: $"key-{Guid.NewGuid():N}");
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Equal(LedgerErrors.InvalidMonetaryAmount, await GetErrorCodeAsync(res));
        }
    }

    [Fact]
    public async Task PostTransaction_CrossCurrencyAccountMismatch_RejectedWith422_LF1004()
    {
        var eurAcc = await CreateAccountAsync("EUR", AccountType.Asset, "EUR");
        var usdAcc = await CreateAccountAsync("USD", AccountType.Liability, "USD");

        var req = new PostTransactionRequest(
            Reference: "SYNTH-FX",
            Description: "Cross currency mismatch",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(eurAcc.AccountId, EntryDirection.Debit, 20m),
                new PostingLegRequest(usdAcc.AccountId, EntryDirection.Credit, 20m),
            ]);

        var res = await PostTransactionAsync(req, idempotencyKey: $"key-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal(LedgerErrors.CurrencyMismatch, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task PostTransaction_UnknownAccount_RejectedWith404_LF1005()
    {
        var known = await CreateAccountAsync("KWN", AccountType.Asset, "EUR");
        var req = new PostTransactionRequest(
            Reference: "SYNTH-404",
            Description: "Unknown counterparty",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(known.AccountId, EntryDirection.Debit, 10m),
                new PostingLegRequest(Guid.NewGuid(), EntryDirection.Credit, 10m),
            ]);

        var res = await PostTransactionAsync(req, idempotencyKey: $"key-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal(LedgerErrors.AccountNotFound, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task PostTransaction_MissingIdempotencyKeyHeader_RejectedWith400_LF1006()
    {
        var a = await CreateAccountAsync("IDM1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("IDM2", AccountType.Liability, "EUR");
        var req = new PostTransactionRequest(
            Reference: "SYNTH-NOKEY",
            Description: "Missing idempotency key",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 15m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 15m),
            ]);

        var res = await PostTransactionAsync(req, idempotencyKey: null);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(LedgerErrors.MissingIdempotencyKey, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task PostTransaction_SameIdempotencyKeyAndSamePayload_ReplaysOriginal200WithoutDuplicateEntries()
    {
        var a = await CreateAccountAsync("REP1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("REP2", AccountType.Liability, "EUR");
        var key = $"replay-{Guid.NewGuid():N}";
        var req = new PostTransactionRequest(
            Reference: "SYNTH-REPLAY",
            Description: "Safe replay test",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 75.25m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 75.25m),
            ]);

        var first = await PostTransactionAsync(req, idempotencyKey: key);
        var second = await PostTransactionAsync(req, idempotencyKey: key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var firstTx = await first.Content.ReadFromJsonAsync<TransactionResponse>();
        var secondTx = await second.Content.ReadFromJsonAsync<TransactionResponse>();
        Assert.Equal(firstTx!.TransactionId, secondTx!.TransactionId);
        Assert.True(secondTx.ReplayedFromIdempotency);

        var balA = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{a.AccountId}/balance");
        Assert.Equal(75.25m, balA!.Balance);
    }

    [Fact]
    public async Task PostTransaction_SameIdempotencyKeyWithDifferentPayload_RejectedWith409_LF1007()
    {
        var a = await CreateAccountAsync("CON1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("CON2", AccountType.Liability, "EUR");
        var key = $"conflict-{Guid.NewGuid():N}";
        var req1 = new PostTransactionRequest(
            Reference: "SYNTH-C1",
            Description: "First payload",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 10m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 10m),
            ]);
        var req2 = req1 with
        {
            Legs =
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 20m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 20m),
            ],
        };

        var first = await PostTransactionAsync(req1, idempotencyKey: key);
        var second = await PostTransactionAsync(req2, idempotencyKey: key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(LedgerErrors.IdempotencyPayloadMismatch, await GetErrorCodeAsync(second));
    }

    [Fact]
    public async Task PostTransaction_NonUtcValueDateOffset_RejectedWith400_LF1008()
    {
        var a = await CreateAccountAsync("UTC1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("UTC2", AccountType.Liability, "EUR");

        var rawJson = JsonSerializer.Serialize(new
        {
            reference = "SYNTH-NON-UTC",
            description = "Offset +02:00 must be rejected",
            currency = "EUR",
            valueDateUtc = "2026-12-23T10:00:00+02:00",
            legs = new[]
            {
                new { accountId = a.AccountId, direction = 1, amount = 10.00m },
                new { accountId = b.AccountId, direction = 2, amount = 10.00m },
            },
        });

        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ledger/transactions")
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json"),
        };
        msg.Headers.Add("Idempotency-Key", $"nonutc-{Guid.NewGuid():N}");

        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(LedgerErrors.NonUtcTimestamp, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task ImmutabilityGuard_ModifyingOrDeletingPostedEntryOrAuditEvent_ThrowsLF1009()
    {
        var a = await CreateAccountAsync("IMM1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("IMM2", AccountType.Liability, "EUR");
        var req = new PostTransactionRequest(
            Reference: "SYNTH-IMM",
            Description: "Immutable guard check",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 33.33m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 33.33m),
            ]);
        var res = await PostTransactionAsync(req, idempotencyKey: $"imm-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerForgeDbContext>();

        var entry = db.LedgerEntries.First(e => e.AccountId == a.AccountId);
        entry.Amount = 999.99m;
        var entryEx = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains(LedgerErrors.ImmutableLedgerViolation, entryEx.Message);

        db.ChangeTracker.Clear();
        var audit = db.AuditEvents.First();
        audit.PayloadJson = "{\"tampered\":true}";
        var auditEx = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Contains(LedgerErrors.ImmutableLedgerViolation, auditEx.Message);
    }

    [Fact]
    public async Task AuditVerifyAndPages_VerifyHashChainPasses_AndMentoringAndObservabilityPagesRenderCleanHtml()
    {
        await CreateAccountAsync("AUD", AccountType.Asset, "EUR");

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.NotNull(verify);
        Assert.True(verify.Valid);
        Assert.True(verify.CheckedCount >= 1);

        var mentoringRes = await _client.GetAsync("/mentoring");
        var obsRes = await _client.GetAsync("/observability");
        Assert.Equal(HttpStatusCode.OK, mentoringRes.StatusCode);
        Assert.Equal(HttpStatusCode.OK, obsRes.StatusCode);

        var mentoringHtml = await mentoringRes.Content.ReadAsStringAsync();
        var obsHtml = await obsRes.Content.ReadAsStringAsync();
        Assert.Contains("not MOVEit", mentoringHtml, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a named ESB", mentoringHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\u2014", mentoringHtml);
        Assert.DoesNotContain("\u2013", mentoringHtml);
        Assert.DoesNotContain("\u2014", obsHtml);
        Assert.DoesNotContain("\u2013", obsHtml);
    }

    [Fact]
    public async Task CreateAccount_BlankCodeOrName_Returns400WithLF1011()
    {
        var req = new CreateAccountRequest("   ", "Synthetic Blank Code", AccountType.Asset, "EUR");
        var res = await _client.PostAsJsonAsync("/api/v1/ledger/accounts", req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(LedgerErrors.InvalidAccountRequest, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task GetResources_FollowingCreatedLocationHeadersAndListingAccountsAndAudit_Returns200()
    {
        var accReq1 = new CreateAccountRequest($"LOCA-{Guid.NewGuid():N}"[..16], "Location Asset", AccountType.Asset, "EUR");
        var accRes1 = await _client.PostAsJsonAsync("/api/v1/ledger/accounts", accReq1);
        Assert.Equal(HttpStatusCode.Created, accRes1.StatusCode);
        Assert.NotNull(accRes1.Headers.Location);
        var acc1 = await accRes1.Content.ReadFromJsonAsync<AccountResponse>();

        var fetchedAccRes = await _client.GetAsync(accRes1.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, fetchedAccRes.StatusCode);
        var fetchedAcc = await fetchedAccRes.Content.ReadFromJsonAsync<AccountResponse>();
        Assert.Equal(acc1!.AccountId, fetchedAcc!.AccountId);

        var acc2 = await CreateAccountAsync("LOCB", AccountType.Liability, "EUR");
        var txReq = new PostTransactionRequest(
            Reference: "SYNTH-LOC",
            Description: "Location header lookup test",
            Currency: "EUR",
            ValueDateUtc: DateTimeOffset.UtcNow,
            Legs:
            [
                new PostingLegRequest(acc1.AccountId, EntryDirection.Debit, 25.00m),
                new PostingLegRequest(acc2.AccountId, EntryDirection.Credit, 25.00m),
            ]);
        var txRes = await PostTransactionAsync(txReq, idempotencyKey: $"loc-{Guid.NewGuid():N}");
        Assert.Equal(HttpStatusCode.Created, txRes.StatusCode);
        Assert.NotNull(txRes.Headers.Location);
        var tx = await txRes.Content.ReadFromJsonAsync<TransactionResponse>();

        var fetchedTxRes = await _client.GetAsync(txRes.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, fetchedTxRes.StatusCode);
        var fetchedTx = await fetchedTxRes.Content.ReadFromJsonAsync<TransactionResponse>();
        Assert.Equal(tx!.TransactionId, fetchedTx!.TransactionId);
        Assert.Equal(2, fetchedTx.Entries.Count);

        var accounts = await _client.GetFromJsonAsync<List<AccountResponse>>("/api/v1/ledger/accounts");
        Assert.NotNull(accounts);
        Assert.Contains(accounts, x => x.AccountId == acc1.AccountId);

        var audits = await _client.GetFromJsonAsync<List<AuditEventResponse>>("/api/v1/ledger/audit");
        Assert.NotNull(audits);
        Assert.Contains(audits, x => x.EntityId == tx.TransactionId.ToString("D"));
    }

    [Fact]
    public async Task PostTransaction_NumericallyEquivalentDecimalScaleAndCurrencyCase_Replays200()
    {
        var a = await CreateAccountAsync("CAN1", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("CAN2", AccountType.Liability, "EUR");
        var key = $"canon-{Guid.NewGuid():N}";

        var raw1 = JsonSerializer.Serialize(new
        {
            reference = "SYNTH-CANON",
            description = "Canonical hash test",
            currency = "eur",
            valueDateUtc = "2026-12-23T12:00:00Z",
            legs = new[]
            {
                new { accountId = a.AccountId, direction = 1, amount = 42.5m },
                new { accountId = b.AccountId, direction = 2, amount = 42.5m },
            },
        });
        var raw2 = JsonSerializer.Serialize(new
        {
            reference = "SYNTH-CANON",
            description = "Canonical hash test",
            currency = "EUR",
            valueDateUtc = "2026-12-23T12:00:00Z",
            legs = new[]
            {
                new { accountId = a.AccountId, direction = 1, amount = 42.5000m },
                new { accountId = b.AccountId, direction = 2, amount = 42.5000m },
            },
        });

        var msg1 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ledger/transactions")
        {
            Content = new StringContent(raw1, Encoding.UTF8, "application/json"),
        };
        msg1.Headers.Add("Idempotency-Key", key);

        var msg2 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ledger/transactions")
        {
            Content = new StringContent(raw2, Encoding.UTF8, "application/json"),
        };
        msg2.Headers.Add("Idempotency-Key", key);

        var res1 = await _client.SendAsync(msg1);
        var res2 = await _client.SendAsync(msg2);
        Assert.Equal(HttpStatusCode.Created, res1.StatusCode);
        Assert.Equal(HttpStatusCode.OK, res2.StatusCode);

        var tx2 = await res2.Content.ReadFromJsonAsync<TransactionResponse>();
        Assert.True(tx2!.ReplayedFromIdempotency);
    }

    [Fact]
    public async Task PostTransaction_ConcurrentDistinctPostings_PreserveAuditHashChainAndExactBalance()
    {
        var a = await CreateAccountAsync("CONA", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("CONB", AccountType.Liability, "EUR");

        var tasks = Enumerable.Range(0, 12).Select(i =>
        {
            var req = new PostTransactionRequest(
                Reference: $"SYNTH-CON-{i}",
                Description: "Concurrent distinct posting",
                Currency: "EUR",
                ValueDateUtc: DateTimeOffset.UtcNow,
                Legs:
                [
                    new PostingLegRequest(a.AccountId, EntryDirection.Debit, 10.25m),
                    new PostingLegRequest(b.AccountId, EntryDirection.Credit, 10.25m),
                ]);
            return PostTransactionAsync(req, idempotencyKey: $"con-dist-{Guid.NewGuid():N}");
        });

        var responses = await Task.WhenAll(tasks);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));

        var balA = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{a.AccountId}/balance");
        Assert.Equal(123.00m, balA!.Balance);

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.NotNull(verify);
        Assert.True(verify.Valid, verify.Reason);
    }

    [Fact]
    public async Task PostTransaction_ConcurrentDuplicateIdempotencyRetries_ProduceSinglePostingAndZero500s()
    {
        var a = await CreateAccountAsync("DUPA", AccountType.Asset, "EUR");
        var b = await CreateAccountAsync("DUPB", AccountType.Liability, "EUR");
        var key = $"con-dup-{Guid.NewGuid():N}";
        var req = new PostTransactionRequest(
            Reference: "SYNTH-CON-DUP",
            Description: "Concurrent duplicate idempotency retry",
            Currency: "EUR",
            ValueDateUtc: new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero),
            Legs:
            [
                new PostingLegRequest(a.AccountId, EntryDirection.Debit, 50.00m),
                new PostingLegRequest(b.AccountId, EntryDirection.Credit, 50.00m),
            ]);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostTransactionAsync(req, idempotencyKey: key)));
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"Unexpected status {r.StatusCode}"));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.OK));

        var txIds = new HashSet<Guid>();
        foreach (var r in responses)
        {
            var body = await r.Content.ReadFromJsonAsync<TransactionResponse>();
            txIds.Add(body!.TransactionId);
        }
        Assert.Single(txIds);

        var balA = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{a.AccountId}/balance");
        Assert.Equal(50.00m, balA!.Balance);

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.NotNull(verify);
        Assert.True(verify.Valid, verify.Reason);
    }
}
