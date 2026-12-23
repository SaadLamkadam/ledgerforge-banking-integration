using System.Collections.Concurrent;

namespace LedgerForge.Api.Services;

public sealed class LedgerMetrics
{
    private long _accountsCreated;
    private long _transactionsPosted;
    private long _idempotencyReplays;
    private long _reconBatchesCompleted;
    private long _reconDeadLettered;
    private long _reconBreaksOpened;
    private readonly ConcurrentDictionary<string, long> _rejectionsByCode = new(StringComparer.Ordinal);

    public void RecordAccountCreated() => Interlocked.Increment(ref _accountsCreated);
    public void RecordTransactionPosted() => Interlocked.Increment(ref _transactionsPosted);
    public void RecordIdempotencyReplay() => Interlocked.Increment(ref _idempotencyReplays);
    public void RecordReconBatchCompleted() => Interlocked.Increment(ref _reconBatchesCompleted);
    public void RecordReconDeadLettered() => Interlocked.Increment(ref _reconDeadLettered);
    public void RecordReconBreaksOpened(int count) => Interlocked.Add(ref _reconBreaksOpened, count);

    public void RecordRejection(string errorCode) =>
        _rejectionsByCode.AddOrUpdate(errorCode, 1, (_, current) => current + 1);

    public LedgerMetricsSnapshot GetSnapshot() =>
        new(
            Interlocked.Read(ref _accountsCreated),
            Interlocked.Read(ref _transactionsPosted),
            Interlocked.Read(ref _idempotencyReplays),
            _rejectionsByCode.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value),
            Interlocked.Read(ref _reconBatchesCompleted),
            Interlocked.Read(ref _reconDeadLettered),
            Interlocked.Read(ref _reconBreaksOpened));
}

public sealed record LedgerMetricsSnapshot(
    long AccountsCreated,
    long TransactionsPosted,
    long IdempotencyReplays,
    IReadOnlyDictionary<string, long> RejectionsByErrorCode,
    long ReconBatchesCompleted = 0,
    long ReconDeadLettered = 0,
    long ReconBreaksOpened = 0);
