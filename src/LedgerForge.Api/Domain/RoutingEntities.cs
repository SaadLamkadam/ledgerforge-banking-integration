namespace LedgerForge.Api.Domain;

public enum PaymentChannel
{
    SepaCreditTransfer = 1,
    CardAuthorizationSettlement = 2,
}

public enum RoutingDestination
{
    LedgerPosted = 1,
    FraudHoldQueue = 2,
    BreaksExceptionQueue = 3,
}

/// <summary>
/// Canonical payment message produced by channel adapters.
/// Pattern note: enterprise integration patterns (EIP) built from primitives,
/// not a named ESB product.
/// </summary>
public sealed record CanonicalPaymentMessage(
    string MessageId,
    PaymentChannel Channel,
    string EndToEndReference,
    decimal Amount,
    string Currency,
    DateTimeOffset ValueDateUtc,
    string DebtorAccountCode,
    string CreditorAccountCode,
    string DebtorCountryIso2,
    string CreditorCountryIso2,
    int RiskSignalScore,
    string CorrelationId);

/// <summary>
/// Append-only audit of each content-based routing decision and idempotent consumer key.
/// </summary>
public sealed class RoutedPaymentRecord
{
    public Guid RoutingId { get; set; }
    public string MessageId { get; set; } = string.Empty;
    public PaymentChannel Channel { get; set; }
    public string PayloadHashSha256 { get; set; } = string.Empty;
    public string EndToEndReference { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateTimeOffset ValueDateUtc { get; set; }
    public RoutingDestination Destination { get; set; }
    public string RuleMatched { get; set; } = string.Empty;
    public Guid? LedgerTransactionId { get; set; }
    public Guid? ReconBreakId { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAtUtc { get; set; }
    public string ResponseBodyJson { get; set; } = string.Empty;
}
