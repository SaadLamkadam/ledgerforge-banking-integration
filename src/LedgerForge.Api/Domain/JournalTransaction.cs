namespace LedgerForge.Api.Domain;

public sealed class JournalTransaction
{
    public Guid TransactionId { get; set; }
    public string Reference { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Currency { get; set; } = "EUR";
    public string IdempotencyKey { get; set; } = string.Empty;
    public DateTimeOffset ValueDateUtc { get; set; }
    public DateTimeOffset PostedAtUtc { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public List<LedgerEntry> Entries { get; set; } = [];
}
