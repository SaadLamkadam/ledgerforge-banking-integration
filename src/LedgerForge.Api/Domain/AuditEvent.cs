namespace LedgerForge.Api.Domain;

public sealed class AuditEvent
{
    public long SequenceNumber { get; set; }
    public Guid AuditEventId { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string Actor { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public string PreviousHash { get; set; } = string.Empty;
    public string EntryHash { get; set; } = string.Empty;
}
