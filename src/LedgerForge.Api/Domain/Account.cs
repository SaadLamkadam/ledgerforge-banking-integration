namespace LedgerForge.Api.Domain;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5,
}

public sealed class Account
{
    public Guid AccountId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    public string Currency { get; set; } = "EUR";
    public DateTimeOffset CreatedAtUtc { get; set; }
}
