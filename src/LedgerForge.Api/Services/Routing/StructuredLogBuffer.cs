using System.Collections.Concurrent;
using LedgerForge.Api.Contracts;

namespace LedgerForge.Api.Services.Routing;

public sealed class StructuredLogBuffer
{
    private const int Capacity = 100;
    private readonly ConcurrentQueue<StructuredLogEntry> _entries = new();

    public void Add(StructuredLogEntry entry)
    {
        _entries.Enqueue(entry);
        while (_entries.Count > Capacity && _entries.TryDequeue(out _))
        {
        }
    }

    public IReadOnlyList<StructuredLogEntry> GetRecent(int max = 50) =>
        _entries.Reverse().Take(Math.Clamp(max, 1, Capacity)).ToList();
}
