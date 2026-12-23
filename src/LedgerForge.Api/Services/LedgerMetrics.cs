using System.Collections.Concurrent;

namespace LedgerForge.Api.Services;

public sealed class LedgerMetrics
{
    private long _accountsCreated;
    private long _transactionsPosted;
    private long _idempotencyReplays;
    private readonly ConcurrentDictionary<string, long> _rejectionsByCode = new(StringComparer.Ordinal);

    public void RecordAccountCreated() => Interlocked.Increment(ref _accountsCreated);
    public void RecordTransactionPosted() => Interlocked.Increment(ref _transactionsPosted);
    public void RecordIdempotencyReplay() => Interlocked.Increment(ref _idempotencyReplays);

    public void RecordRejection(string errorCode) =>
        _rejectionsByCode.AddOrUpdate(errorCode, 1, (_, current) => current + 1);

    public LedgerMetricsSnapshot GetSnapshot() =>
        new(
            Interlocked.Read(ref _accountsCreated),
            Interlocked.Read(ref _transactionsPosted),
            Interlocked.Read(ref _idempotencyReplays),
            _rejectionsByCode.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value));
}

public sealed record LedgerMetricsSnapshot(
    long AccountsCreated,
    long TransactionsPosted,
    long IdempotencyReplays,
    IReadOnlyDictionary<string, long> RejectionsByErrorCode);
