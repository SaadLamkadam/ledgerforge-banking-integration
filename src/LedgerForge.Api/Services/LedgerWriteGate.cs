namespace LedgerForge.Api.Services;

/// <summary>
/// Process-level serialization gate for write operations that append to the
/// SHA-256 hash-chained audit log. On SQL Server, this pairs with
/// IsolationLevel.Serializable transactions for multi-replica safety.
/// </summary>
public sealed class LedgerWriteGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);
    }

    public void Release()
    {
        _semaphore.Release();
    }
}
