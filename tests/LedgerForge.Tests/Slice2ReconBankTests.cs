using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using LedgerForge.Api.Infrastructure;
using LedgerForge.Api.Services.Recon;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerForge.Tests;

public sealed class Slice2ReconBankTests : IClassFixture<LedgerTestFactory>
{
    private readonly LedgerTestFactory _factory;
    private readonly HttpClient _client;

    public Slice2ReconBankTests(LedgerTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private static string Sha256Hex(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private async Task<(AccountResponse Asset, AccountResponse Liability)> CreatePairAsync(string prefix)
    {
        var aRes = await _client.PostAsJsonAsync("/api/v1/ledger/accounts",
            new CreateAccountRequest($"{prefix}A-{Guid.NewGuid():N}"[..16], "Asset", AccountType.Asset, "EUR"));
        var bRes = await _client.PostAsJsonAsync("/api/v1/ledger/accounts",
            new CreateAccountRequest($"{prefix}B-{Guid.NewGuid():N}"[..16], "Liability", AccountType.Liability, "EUR"));
        Assert.Equal(HttpStatusCode.Created, aRes.StatusCode);
        Assert.Equal(HttpStatusCode.Created, bRes.StatusCode);
        return ((await aRes.Content.ReadFromJsonAsync<AccountResponse>())!, (await bRes.Content.ReadFromJsonAsync<AccountResponse>())!);
    }

    private async Task PostLedgerAsync(string reference, AccountResponse debitAcc, AccountResponse creditAcc, decimal amount, string currency = "EUR")
    {
        var req = new PostTransactionRequest(
            Reference: reference,
            Description: "Synthetic ReconBank baseline posting",
            Currency: currency,
            ValueDateUtc: new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero),
            Legs:
            [
                new PostingLegRequest(debitAcc.AccountId, EntryDirection.Debit, amount),
                new PostingLegRequest(creditAcc.AccountId, EntryDirection.Credit, amount),
            ]);
        var msg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ledger/transactions")
        {
            Content = JsonContent.Create(req),
        };
        msg.Headers.Add("Idempotency-Key", $"recon-base-{Guid.NewGuid():N}");
        var res = await _client.SendAsync(msg);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
    }

    [Fact]
    public async Task MftPoll_ValidStatementMatchingLedger_VerifiesSha256WritesAckReceiptAndZeroBreaks()
    {
        var (a, b) = await CreatePairAsync("R1");
        var extRef = $"STMT-{Guid.NewGuid():N}"[..18];
        await PostLedgerAsync(extRef, a, b, 150.2500m);

        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  $"{extRef},{a.Code},Debit,150.2500,EUR,2026-12-23T12:00:00Z\n";
        var fileName = $"stmt-ok-{Guid.NewGuid():N}.csv";

        var stageRes = await _client.PostAsJsonAsync("/api/v1/recon/mft/stage", new StageMftStatementRequest(fileName, csv));
        Assert.Equal(HttpStatusCode.Created, stageRes.StatusCode);

        var pollRes = await _client.PostAsJsonAsync("/api/v1/recon/mft/poll", new PollMftRequest(fileName));
        Assert.Equal(HttpStatusCode.OK, pollRes.StatusCode);
        var batches = await pollRes.Content.ReadFromJsonAsync<List<ReconBatchResponse>>();
        Assert.NotNull(batches);
        var batch = Assert.Single(batches);
        Assert.Equal(ReconBatchStatus.Completed, batch.Status);
        Assert.Equal(1, batch.TotalLines);
        Assert.Equal(1, batch.MatchedCount);
        Assert.Equal(0, batch.BreakCount);
        Assert.Contains("not MOVEit", batch.PatternNote, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(batch.AckReceiptPath);
        Assert.True(File.Exists(batch.AckReceiptPath));

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.True(verify!.Valid, verify.Reason);
    }

    [Fact]
    public async Task MftPoll_StatementWithMissingAndMismatchedAmounts_QueuesTypedReconciliationBreaks()
    {
        var (a, b) = await CreatePairAsync("R2");
        var refMatch = $"MT-{Guid.NewGuid():N}"[..16];
        var refAmt = $"AM-{Guid.NewGuid():N}"[..16];
        var refMiss = $"MS-{Guid.NewGuid():N}"[..16];
        await PostLedgerAsync(refMatch, a, b, 20.00m);
        await PostLedgerAsync(refAmt, a, b, 100.00m);

        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  $"{refMatch},{a.Code},Debit,20.0000,EUR,2026-12-23T12:00:00Z\n" +
                  $"{refAmt},{a.Code},Debit,95.0000,EUR,2026-12-23T12:00:00Z\n" +
                  $"{refMiss},{a.Code},Debit,40.0000,EUR,2026-12-23T12:00:00Z\n";
        var fileName = $"stmt-breaks-{Guid.NewGuid():N}.csv";

        await _client.PostAsJsonAsync("/api/v1/recon/mft/stage", new StageMftStatementRequest(fileName, csv));
        var pollRes = await _client.PostAsJsonAsync("/api/v1/recon/mft/poll", new PollMftRequest(fileName));
        Assert.Equal(HttpStatusCode.OK, pollRes.StatusCode);

        var batch = Assert.Single((await pollRes.Content.ReadFromJsonAsync<List<ReconBatchResponse>>())!);
        Assert.Equal(ReconBatchStatus.Completed, batch.Status);
        Assert.Equal(3, batch.TotalLines);
        Assert.Equal(1, batch.MatchedCount);
        Assert.Equal(2, batch.BreakCount);

        var breaks = await _client.GetFromJsonAsync<List<ReconBreakResponse>>("/api/v1/recon/breaks?status=Open");
        Assert.NotNull(breaks);
        Assert.Contains(breaks, x => x.ExternalReference == refAmt && x.BreakType == ReconBreakType.AmountMismatch && x.ObservedLedgerAmount == 100.00m);
        Assert.Contains(breaks, x => x.ExternalReference == refMiss && x.BreakType == ReconBreakType.MissingInLedger);
    }

    [Fact]
    public async Task MftPoll_TamperedFileFailingSha256Checksum_QuarantinesToDeadLetterWithReasonFileBeforeProcessing()
    {
        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  "SYNTH-TAMPER,FAKE,Debit,10.0000,EUR,2026-12-23T12:00:00Z\n";
        var fileName = $"stmt-tamper-{Guid.NewGuid():N}.csv";
        var wrongHash = new string('a', 64);

        await _client.PostAsJsonAsync("/api/v1/recon/mft/stage", new StageMftStatementRequest(fileName, csv, OverrideSha256: wrongHash));
        var pollRes = await _client.PostAsJsonAsync("/api/v1/recon/mft/poll", new PollMftRequest(fileName));
        Assert.Equal(HttpStatusCode.OK, pollRes.StatusCode);

        var batch = Assert.Single((await pollRes.Content.ReadFromJsonAsync<List<ReconBatchResponse>>())!);
        Assert.Equal(ReconBatchStatus.DeadLettered, batch.Status);
        Assert.Equal(LedgerErrors.ReconChecksumMismatch, batch.FailureCode);
        Assert.Equal(0, batch.TotalLines);
        Assert.NotNull(batch.DeadLetterPath);
        Assert.NotNull(batch.ReasonFilePath);
        Assert.True(File.Exists(batch.DeadLetterPath));
        Assert.True(File.Exists(batch.ReasonFilePath));
        var reasonText = await File.ReadAllTextAsync(batch.ReasonFilePath!);
        Assert.Contains(LedgerErrors.ReconChecksumMismatch, reasonText);
    }

    [Fact]
    public async Task MftPoll_MalformedNonUtcOrBadScaleCsv_QuarantinesToDeadLetterWithReasonFile()
    {
        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  "SYNTH-BAD,FAKE,Debit,10.12345,EUR,2026-12-23T12:00:00+02:00\n";
        var fileName = $"stmt-malformed-{Guid.NewGuid():N}.csv";

        await _client.PostAsJsonAsync("/api/v1/recon/mft/stage", new StageMftStatementRequest(fileName, csv));
        var pollRes = await _client.PostAsJsonAsync("/api/v1/recon/mft/poll", new PollMftRequest(fileName));
        Assert.Equal(HttpStatusCode.OK, pollRes.StatusCode);

        var batch = Assert.Single((await pollRes.Content.ReadFromJsonAsync<List<ReconBatchResponse>>())!);
        Assert.Equal(ReconBatchStatus.DeadLettered, batch.Status);
        Assert.Equal(LedgerErrors.ReconMalformedStatement, batch.FailureCode);
        Assert.NotNull(batch.ReasonFilePath);
        Assert.True(File.Exists(batch.ReasonFilePath));
    }

    [Fact]
    public async Task MftPoll_TransientSftpFailuresThenSuccess_RetriesWithExponentialBackoffAndCompletes()
    {
        var (a, b) = await CreatePairAsync("R3");
        var extRef = $"RT-{Guid.NewGuid():N}"[..16];
        await PostLedgerAsync(extRef, a, b, 30.00m);

        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  $"{extRef},{a.Code},Debit,30.0000,EUR,2026-12-23T12:00:00Z\n";
        var fileName = $"stmt-retry-{Guid.NewGuid():N}.csv";
        var delays = new List<TimeSpan>();
        var flaky = new FlakyMemorySftpClient(fileName, Encoding.UTF8.GetBytes(csv), Encoding.UTF8.GetBytes(Sha256Hex(csv)), failCountBeforeSuccess: 2);

        using var scope = _factory.Services.CreateScope();
        var recon = scope.ServiceProvider.GetRequiredService<ReconBankService>();
        var batch = await recon.ProcessFileWithPickupAsync(
            flaky,
            fileName,
            $"corr-retry-{Guid.NewGuid():N}",
            delayAsync: (_, span, _) =>
            {
                delays.Add(span);
                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(ReconBatchStatus.Completed, batch.Status);
        Assert.Equal(3, batch.AttemptCount);
        Assert.Equal(2, delays.Count);
        Assert.True(delays[1] > delays[0]);
        Assert.Equal(1, batch.MatchedCount);
    }

    [Fact]
    public async Task MftPoll_ExhaustedSftpRetries_WritesDeadLetterReasonAndAppendsAuditEvent()
    {
        var fileName = $"stmt-exhaust-{Guid.NewGuid():N}.csv";
        var flaky = new FlakyMemorySftpClient(fileName, [], [], failCountBeforeSuccess: 10);

        using var scope = _factory.Services.CreateScope();
        var recon = scope.ServiceProvider.GetRequiredService<ReconBankService>();
        var batch = await recon.ProcessFileWithPickupAsync(
            flaky,
            fileName,
            $"corr-exh-{Guid.NewGuid():N}",
            delayAsync: (_, _, _) => Task.CompletedTask,
            CancellationToken.None);

        Assert.Equal(ReconBatchStatus.DeadLettered, batch.Status);
        Assert.Equal(3, batch.AttemptCount);
        Assert.Equal(LedgerErrors.ReconPickupExhausted, batch.FailureCode);
        Assert.NotNull(batch.ReasonFilePath);
        Assert.True(File.Exists(batch.ReasonFilePath));

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.True(verify!.Valid, verify.Reason);
    }

    [Fact]
    public async Task ResolveBreak_OpenBreakWithResolutionNote_TransitionsToResolvedAndPreservesAuditHashChain()
    {
        var (a, _) = await CreatePairAsync("R4");
        var refMiss = $"RS-{Guid.NewGuid():N}"[..16];
        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  $"{refMiss},{a.Code},Debit,77.0000,EUR,2026-12-23T12:00:00Z\n";
        var fileName = $"stmt-resolve-{Guid.NewGuid():N}.csv";

        await _client.PostAsJsonAsync("/api/v1/recon/mft/stage", new StageMftStatementRequest(fileName, csv));
        await _client.PostAsJsonAsync("/api/v1/recon/mft/poll", new PollMftRequest(fileName));

        var openBreaks = await _client.GetFromJsonAsync<List<ReconBreakResponse>>("/api/v1/recon/breaks?status=Open");
        var target = openBreaks!.First(x => x.ExternalReference == refMiss);

        var resolveMsg = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/recon/breaks/{target.BreakId}/resolve")
        {
            Content = JsonContent.Create(new ResolveBreakRequest("Matched manually after synthetic cutover delay.")),
        };
        resolveMsg.Headers.Add("Idempotency-Key", $"res-brk-{Guid.NewGuid():N}");
        var resolveRes = await _client.SendAsync(resolveMsg);
        Assert.Equal(HttpStatusCode.OK, resolveRes.StatusCode);

        var resolved = await resolveRes.Content.ReadFromJsonAsync<ReconBreakResponse>();
        Assert.Equal(ReconBreakStatus.Resolved, resolved!.Status);
        Assert.NotNull(resolved.ResolvedAtUtc);
        Assert.Equal(TimeSpan.Zero, resolved.ResolvedAtUtc.Value.Offset);

        var verify = await _client.GetFromJsonAsync<AuditVerifyResponse>("/api/v1/ledger/audit/verify");
        Assert.True(verify!.Valid, verify.Reason);
    }

    [Fact]
    public async Task SshNetSftpPickup_LiveContainerWhenConfiguredOrBackoffOnUnreachablePort_BehavesDeterministically()
    {
        var sftpEnv = Environment.GetEnvironmentVariable("LEDGERFORGE_TEST_SFTP");
        if (string.IsNullOrWhiteSpace(sftpEnv))
        {
            var deadClient = new SshNetSftpPickupClient("127.0.0.1", 1, "nouser", "nopass", "/inbox");
            using var scope = _factory.Services.CreateScope();
            var recon = scope.ServiceProvider.GetRequiredService<ReconBankService>();
            var batch = await recon.ProcessFileWithPickupAsync(
                deadClient,
                "unreachable.csv",
                "corr-sftp-unreachable",
                delayAsync: (_, _, _) => Task.CompletedTask,
                CancellationToken.None);
            Assert.Equal(ReconBatchStatus.DeadLettered, batch.Status);
            Assert.Equal(LedgerErrors.ReconPickupExhausted, batch.FailureCode);
            return;
        }

        var parts = sftpEnv.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .ToDictionary(kv => kv[0].Trim(), kv => kv[1].Trim(), StringComparer.OrdinalIgnoreCase);

        var host = parts["Host"];
        var port = int.Parse(parts["Port"]);
        var user = parts["Username"];
        var pass = parts["Password"];
        var remotePath = parts["RemotePath"];

        var (a, b) = await CreatePairAsync("SF");
        var extRef = $"SFTP-{Guid.NewGuid():N}"[..18];
        await PostLedgerAsync(extRef, a, b, 210.50m);
        var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                  $"{extRef},{a.Code},Debit,210.5000,EUR,2026-12-23T12:00:00Z\n";
        var fileName = $"sftp-live-{Guid.NewGuid():N}.csv";

        var liveClient = new SshNetSftpPickupClient(host, port, user, pass, remotePath);
        await liveClient.UploadFileBytesAsync(fileName, Encoding.UTF8.GetBytes(csv), CancellationToken.None);
        await liveClient.UploadFileBytesAsync($"{fileName}.sha256", Encoding.UTF8.GetBytes(Sha256Hex(csv)), CancellationToken.None);

        using var liveScope = _factory.Services.CreateScope();
        var liveRecon = liveScope.ServiceProvider.GetRequiredService<ReconBankService>();
        var liveBatch = await liveRecon.ProcessFileWithPickupAsync(
            liveClient,
            fileName,
            "corr-sftp-live",
            delayAsync: (_, _, _) => Task.CompletedTask,
            CancellationToken.None);

        Assert.Equal(ReconBatchStatus.Completed, liveBatch.Status);
        Assert.Equal(1, liveBatch.MatchedCount);
        Assert.Equal(0, liveBatch.BreakCount);
        Assert.True(File.Exists(liveBatch.AckReceiptPath));
    }

    private sealed class FlakyMemorySftpClient(
        string fileName,
        byte[] csvBytes,
        byte[] shaBytes,
        int failCountBeforeSuccess) : ISftpPickupClient
    {
        private int _calls;

        public Task<IReadOnlyList<string>> ListPendingStatementFilesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([fileName]);

        public Task<byte[]> DownloadFileBytesAsync(string targetFileName, CancellationToken cancellationToken)
        {
            if (targetFileName == fileName)
            {
                _calls++;
                if (_calls <= failCountBeforeSuccess)
                {
                    throw new IOException($"Synthetic transient SFTP failure #{_calls}");
                }
                return Task.FromResult(csvBytes);
            }
            if (targetFileName == $"{fileName}.sha256")
            {
                return Task.FromResult(shaBytes);
            }
            throw new FileNotFoundException(targetFileName);
        }

        public Task UploadFileBytesAsync(string targetFileName, byte[] content, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task ArchiveRemoteFileAsync(string targetFileName, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
