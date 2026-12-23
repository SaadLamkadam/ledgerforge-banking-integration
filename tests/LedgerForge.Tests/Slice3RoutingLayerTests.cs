using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using Xunit;

namespace LedgerForge.Tests;

public sealed class Slice3RoutingLayerTests : IClassFixture<LedgerTestFactory>
{
    private readonly HttpClient _client;

    public Slice3RoutingLayerTests(LedgerTestFactory factory)
    {
        _client = factory.CreateClient();
    }

    private async Task<(AccountResponse Debtor, AccountResponse Creditor)> CreatePairAsync(string prefix, string currency = "EUR")
    {
        var dRes = await _client.PostAsJsonAsync("/api/v1/ledger/accounts",
            new CreateAccountRequest($"{prefix}D-{Guid.NewGuid():N}"[..16], "Debtor", AccountType.Asset, currency));
        var cRes = await _client.PostAsJsonAsync("/api/v1/ledger/accounts",
            new CreateAccountRequest($"{prefix}C-{Guid.NewGuid():N}"[..16], "Creditor", AccountType.Liability, currency));
        Assert.Equal(HttpStatusCode.Created, dRes.StatusCode);
        Assert.Equal(HttpStatusCode.Created, cRes.StatusCode);
        return ((await dRes.Content.ReadFromJsonAsync<AccountResponse>())!, (await cRes.Content.ReadFromJsonAsync<AccountResponse>())!);
    }

    private static async Task<string> GetErrorCodeAsync(HttpResponseMessage response)
    {
        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("errorCode").GetString() ?? string.Empty;
    }

    [Fact]
    public async Task RouteSepa_ValidEurTransferBetweenExistingAccounts_AdaptsToCanonicalAndPostsBalancedLedgerEntries()
    {
        var (debtor, creditor) = await CreatePairAsync("S1");
        var msgId = $"SEPA-{Guid.NewGuid():N}"[..20];
        var req = new SepaPaymentInputRequest(
            MsgId: msgId,
            EndToEndId: $"E2E-{Guid.NewGuid():N}"[..18],
            InstdAmt: 245.7500m,
            Currency: "EUR",
            ReqdExctnDtUtc: new DateTimeOffset(2026, 12, 23, 14, 0, 0, TimeSpan.Zero),
            DebtorIban: "MT84MALT011000012345MTLCAST001S",
            CreditorIban: "DE89370400440532013000",
            DebtorLedgerAccountCode: debtor.Code,
            CreditorLedgerAccountCode: creditor.Code,
            RemittanceInfo: "Synthetic SEPA invoice");

        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/routing/sepa") { Content = JsonContent.Create(req) };
        msg.Headers.Add("X-Correlation-Id", "corr-sepa-ok");
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var routed = await res.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.NotNull(routed);
        Assert.Equal(RoutingDestination.LedgerPosted, routed.Destination);
        Assert.NotNull(routed.LedgerTransactionId);
        Assert.Equal("corr-sepa-ok", routed.CorrelationId);
        Assert.Contains("not a named ESB", routed.PatternNote, StringComparison.OrdinalIgnoreCase);

        Assert.NotNull(res.Headers.Location);
        var fetchedRes = await _client.GetAsync(res.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, fetchedRes.StatusCode);
        var fetched = await fetchedRes.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.Equal(routed.RoutingId, fetched!.RoutingId);

        var bal = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{debtor.AccountId}/balance");
        Assert.Equal(245.7500m, bal!.Balance);
    }

    [Fact]
    public async Task RouteCard_AuthenticatedLowRiskSettlement_AdaptsToCanonicalAndPostsToLedgerWithCorrelationId()
    {
        var (clearing, merchant) = await CreatePairAsync("C1");
        var req = new CardPaymentInputRequest(
            RetrievalReferenceNumber: $"RRN-{Guid.NewGuid():N}"[..16],
            Stan: "123456",
            AuthCode: "AUTH99",
            DecimalAmount: 89.9900m,
            Currency: "EUR",
            CaptureTimestampUtc: new DateTimeOffset(2026, 12, 23, 14, 15, 0, TimeSpan.Zero),
            MaskedPanToken: "411111******1111",
            MerchantCountryIso2: "MT",
            IssuerCountryIso2: "MT",
            Mcc: "5411",
            ThreeDsAuthenticated: true,
            MerchantSettlementAccountCode: merchant.Code,
            CardSchemeClearingAccountCode: clearing.Code);

        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/routing/card") { Content = JsonContent.Create(req) };
        msg.Headers.Add("X-Correlation-Id", "corr-card-ok");
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var routed = await res.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.Equal(RoutingDestination.LedgerPosted, routed!.Destination);
        Assert.NotNull(routed.LedgerTransactionId);
        Assert.Equal("corr-card-ok", routed.CorrelationId);
    }

    [Fact]
    public async Task RouteCard_UnmaskedFullPan_RejectedAtAdapterBoundaryWith400_LF3002()
    {
        var (clearing, merchant) = await CreatePairAsync("C2");
        var req = new CardPaymentInputRequest(
            RetrievalReferenceNumber: $"RRN-{Guid.NewGuid():N}"[..16],
            Stan: "654321",
            AuthCode: "AUTH01",
            DecimalAmount: 19.9900m,
            Currency: "EUR",
            CaptureTimestampUtc: new DateTimeOffset(2026, 12, 23, 14, 20, 0, TimeSpan.Zero),
            MaskedPanToken: "4111111111111111",
            MerchantCountryIso2: "MT",
            IssuerCountryIso2: "MT",
            Mcc: "5411",
            ThreeDsAuthenticated: true,
            MerchantSettlementAccountCode: merchant.Code,
            CardSchemeClearingAccountCode: clearing.Code);

        var res = await _client.PostAsJsonAsync("/api/v1/routing/card", req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(LedgerErrors.InvalidCardPayload, await GetErrorCodeAsync(res));
    }

    [Fact]
    public async Task RouteSepa_HighValueOrBlockedCountry_ContentBasedRouterHoldsInFraudQueueWithoutTouchingLedger()
    {
        var (debtor, creditor) = await CreatePairAsync("S2");
        var req = new SepaPaymentInputRequest(
            MsgId: $"SEPA-HV-{Guid.NewGuid():N}"[..20],
            EndToEndId: $"E2E-{Guid.NewGuid():N}"[..18],
            InstdAmt: 15000.0000m,
            Currency: "EUR",
            ReqdExctnDtUtc: new DateTimeOffset(2026, 12, 23, 14, 30, 0, TimeSpan.Zero),
            DebtorIban: "XX84MALT011000012345MTLCAST001S",
            CreditorIban: "DE89370400440532013000",
            DebtorLedgerAccountCode: debtor.Code,
            CreditorLedgerAccountCode: creditor.Code,
            RemittanceInfo: "Synthetic fraud hold test");

        var res = await _client.PostAsJsonAsync("/api/v1/routing/sepa", req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var routed = await res.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.Equal(RoutingDestination.FraudHoldQueue, routed!.Destination);
        Assert.Null(routed.LedgerTransactionId);

        var bal = await _client.GetFromJsonAsync<AccountBalanceResponse>($"/api/v1/ledger/accounts/{debtor.AccountId}/balance");
        Assert.Equal(0m, bal!.Balance);

        var holds = await _client.GetFromJsonAsync<List<PaymentRoutingResponse>>("/api/v1/routing/fraud-holds");
        Assert.Contains(holds!, h => h.RoutingId == routed.RoutingId);
    }

    [Fact]
    public async Task RouteCard_HighRiskUnauthenticatedCrossBorder_ContentBasedRouterHoldsInFraudQueue()
    {
        var (clearing, merchant) = await CreatePairAsync("C3");
        var req = new CardPaymentInputRequest(
            RetrievalReferenceNumber: $"RRN-{Guid.NewGuid():N}"[..16],
            Stan: "111222",
            AuthCode: "AUTH55",
            DecimalAmount: 4500.0000m,
            Currency: "EUR",
            CaptureTimestampUtc: new DateTimeOffset(2026, 12, 23, 14, 35, 0, TimeSpan.Zero),
            MaskedPanToken: "550000******0004",
            MerchantCountryIso2: "MT",
            IssuerCountryIso2: "US",
            Mcc: "7995",
            ThreeDsAuthenticated: false,
            MerchantSettlementAccountCode: merchant.Code,
            CardSchemeClearingAccountCode: clearing.Code);

        var res = await _client.PostAsJsonAsync("/api/v1/routing/card", req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var routed = await res.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.Equal(RoutingDestination.FraudHoldQueue, routed!.Destination);
        Assert.Null(routed.LedgerTransactionId);
    }

    [Fact]
    public async Task RouteSepa_UnknownLedgerAccountOrCurrencyMismatch_RoutesToBreaksQueueAndCreatesOpenBreak()
    {
        var req = new SepaPaymentInputRequest(
            MsgId: $"SEPA-BRK-{Guid.NewGuid():N}"[..20],
            EndToEndId: $"E2E-BRK-{Guid.NewGuid():N}"[..18],
            InstdAmt: 55.0000m,
            Currency: "EUR",
            ReqdExctnDtUtc: new DateTimeOffset(2026, 12, 23, 14, 40, 0, TimeSpan.Zero),
            DebtorIban: "MT84MALT011000012345MTLCAST001S",
            CreditorIban: "DE89370400440532013000",
            DebtorLedgerAccountCode: "MISSING-DEBTOR",
            CreditorLedgerAccountCode: "MISSING-CREDITOR",
            RemittanceInfo: "Synthetic missing account break");

        var res = await _client.PostAsJsonAsync("/api/v1/routing/sepa", req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);

        var routed = await res.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.Equal(RoutingDestination.BreaksExceptionQueue, routed!.Destination);
        Assert.NotNull(routed.ReconBreakId);

        var breaks = await _client.GetFromJsonAsync<List<ReconBreakResponse>>("/api/v1/recon/breaks?status=Open");
        Assert.Contains(breaks!, b => b.BreakId == routed.ReconBreakId);
    }

    [Fact]
    public async Task IdempotentConsumer_DuplicateMessageIdReplays200_MutatedPayloadReturns409_LF3003()
    {
        var (debtor, creditor) = await CreatePairAsync("S3");
        var msgId = $"SEPA-IDM-{Guid.NewGuid():N}"[..20];
        var req = new SepaPaymentInputRequest(
            MsgId: msgId,
            EndToEndId: $"E2E-IDM-{Guid.NewGuid():N}"[..18],
            InstdAmt: 120.0000m,
            Currency: "EUR",
            ReqdExctnDtUtc: new DateTimeOffset(2026, 12, 23, 14, 45, 0, TimeSpan.Zero),
            DebtorIban: "MT84MALT011000012345MTLCAST001S",
            CreditorIban: "DE89370400440532013000",
            DebtorLedgerAccountCode: debtor.Code,
            CreditorLedgerAccountCode: creditor.Code,
            RemittanceInfo: "Synthetic idempotent consumer test");

        var first = await _client.PostAsJsonAsync("/api/v1/routing/sepa", req);
        var replay = await _client.PostAsJsonAsync("/api/v1/routing/sepa", req);
        var mutated = await _client.PostAsJsonAsync("/api/v1/routing/sepa", req with { InstdAmt = 999.0000m });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, mutated.StatusCode);
        Assert.Equal(LedgerErrors.RoutingMessageConflict, await GetErrorCodeAsync(mutated));

        var replayBody = await replay.Content.ReadFromJsonAsync<PaymentRoutingResponse>();
        Assert.True(replayBody!.ReplayedFromIdempotency);
    }

    [Fact]
    public async Task ObservabilityAndAuditChain_AfterAllThreeSlices_ReportsStructuredCorrelationLogsAndValidHashChain()
    {
        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.True(verify!.Valid, verify.Reason);

        var obsRes = await _client.GetAsync("/observability");
        Assert.Equal(HttpStatusCode.OK, obsRes.StatusCode);
        var obsHtml = await obsRes.Content.ReadAsStringAsync();
        Assert.Contains("Structured Correlation Logs", obsHtml);
        Assert.DoesNotContain("\u2014", obsHtml);
        Assert.DoesNotContain("\u2013", obsHtml);

        var snapRes = await _client.GetAsync("/api/v1/observability/snapshot");
        Assert.Equal(HttpStatusCode.OK, snapRes.StatusCode);
    }
}
