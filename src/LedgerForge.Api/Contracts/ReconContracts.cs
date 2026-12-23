using LedgerForge.Api.Domain;

namespace LedgerForge.Api.Contracts;

public sealed record StageMftStatementRequest(
    string FileName,
    string CsvContent,
    string? OverrideSha256 = null);

public sealed record PollMftRequest(
    string? FileName = null);

public sealed record ResolveBreakRequest(
    string ResolutionNote);

public sealed record ReconBatchResponse(
    Guid BatchId,
    string FileName,
    string ExpectedSha256,
    string ComputedSha256,
    ReconBatchStatus Status,
    int AttemptCount,
    int TotalLines,
    int MatchedCount,
    int BreakCount,
    string? AckReceiptPath,
    string? DeadLetterPath,
    string? ReasonFilePath,
    string? FailureCode,
    string? FailureReason,
    string CorrelationId,
    DateTimeOffset ProcessedAtUtc,
    string PatternNote);

public sealed record ReconBreakResponse(
    Guid BreakId,
    Guid? BatchId,
    int StatementLineNumber,
    string ExternalReference,
    ReconBreakType BreakType,
    ReconBreakStatus Status,
    decimal ExpectedAmount,
    decimal? ObservedLedgerAmount,
    string Currency,
    string Detail,
    string? ResolutionNote,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ResolvedAtUtc);
