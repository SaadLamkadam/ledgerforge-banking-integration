using LedgerForge.Api.Domain;

namespace LedgerForge.Api.Contracts;

public sealed record SepaPaymentInputRequest(
    string MsgId,
    string EndToEndId,
    decimal InstdAmt,
    string Currency,
    DateTimeOffset ReqdExctnDtUtc,
    string DebtorIban,
    string CreditorIban,
    string DebtorLedgerAccountCode,
    string CreditorLedgerAccountCode,
    string RemittanceInfo);

public sealed record CardPaymentInputRequest(
    string RetrievalReferenceNumber,
    string Stan,
    string AuthCode,
    decimal DecimalAmount,
    string Currency,
    DateTimeOffset CaptureTimestampUtc,
    string MaskedPanToken,
    string MerchantCountryIso2,
    string IssuerCountryIso2,
    string Mcc,
    bool ThreeDsAuthenticated,
    string MerchantSettlementAccountCode,
    string CardSchemeClearingAccountCode);

public sealed record PaymentRoutingResponse(
    Guid RoutingId,
    string MessageId,
    PaymentChannel Channel,
    string EndToEndReference,
    decimal Amount,
    string Currency,
    RoutingDestination Destination,
    string RuleMatched,
    Guid? LedgerTransactionId,
    Guid? ReconBreakId,
    string CorrelationId,
    DateTimeOffset ProcessedAtUtc,
    bool ReplayedFromIdempotency,
    string PatternNote);

public sealed record StructuredLogEntry(
    DateTimeOffset TimestampUtc,
    string Level,
    string EventName,
    string CorrelationId,
    string MessageId,
    string Channel,
    string Destination,
    string RuleMatched,
    long DurationMs);
