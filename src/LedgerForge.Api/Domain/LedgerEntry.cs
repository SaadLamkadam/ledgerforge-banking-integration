namespace LedgerForge.Api.Domain;

public enum EntryDirection
{
    Debit = 1,
    Credit = 2,
}

public sealed class LedgerEntry
{
    public Guid EntryId { get; set; }
    public Guid TransactionId { get; set; }
    public JournalTransaction? Transaction { get; set; }
    public Guid AccountId { get; set; }
    public Account? Account { get; set; }
    public EntryDirection Direction { get; set; }
    public decimal Amount { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
}
