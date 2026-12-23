using LedgerForge.Api.Domain;

namespace LedgerForge.Api.Contracts;

public sealed record CreateAccountRequest(
    string Code,
    string Name,
    AccountType AccountType,
    string Currency);

public sealed record AccountResponse(
    Guid AccountId,
    string Code,
    string Name,
    AccountType AccountType,
    string Currency,
    DateTimeOffset CreatedAtUtc);

public sealed record PostingLegRequest(
    Guid AccountId,
    EntryDirection Direction,
    decimal Amount);

public sealed record PostTransactionRequest(
    string Reference,
    string Description,
    string Currency,
    DateTimeOffset ValueDateUtc,
    List<PostingLegRequest> Legs);

public sealed record LedgerEntryResponse(
    Guid EntryId,
    Guid AccountId,
    EntryDirection Direction,
    decimal Amount);

public sealed record TransactionResponse(
    Guid TransactionId,
    string Reference,
    string Description,
    string Currency,
    string IdempotencyKey,
    DateTimeOffset ValueDateUtc,
    DateTimeOffset PostedAtUtc,
    string CorrelationId,
    decimal TotalDebits,
    decimal TotalCredits,
    bool ReplayedFromIdempotency,
    IReadOnlyList<LedgerEntryResponse> Entries);

public sealed record AccountBalanceResponse(
    Guid AccountId,
    string Code,
    string Name,
    AccountType AccountType,
    string Currency,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal Balance);

public sealed record AuditVerifyResponse(
    bool Valid,
    int CheckedCount,
    long? FirstBrokenSequenceNumber,
    string Reason);

public sealed record AuditEventResponse(
    long SequenceNumber,
    Guid AuditEventId,
    DateTimeOffset OccurredAtUtc,
    string EventType,
    string Actor,
    string CorrelationId,
    string EntityType,
    string EntityId,
    string PreviousHash,
    string EntryHash);
