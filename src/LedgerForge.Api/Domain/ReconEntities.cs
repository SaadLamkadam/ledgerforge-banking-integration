namespace LedgerForge.Api.Domain;

public enum ReconBatchStatus
{
    Completed = 1,
    DeadLettered = 2,
}

public enum ReconBreakType
{
    MissingInLedger = 1,
    AmountMismatch = 2,
    CurrencyMismatch = 3,
    DirectionMismatch = 4,
    UnreconciledLedgerEntry = 5,
}

public enum ReconBreakStatus
{
    Open = 1,
    Resolved = 2,
}

/// <summary>
/// Tracks one managed file transfer (MFT) pickup and reconciliation attempt.
/// Pattern note: built from primitives, not MOVEit product experience.
/// </summary>
public sealed class ReconFileTransferBatch
{
    public Guid BatchId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ExpectedSha256 { get; set; } = string.Empty;
    public string ComputedSha256 { get; set; } = string.Empty;
    public ReconBatchStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public int TotalLines { get; set; }
    public int MatchedCount { get; set; }
    public int BreakCount { get; set; }
    public string? AckReceiptPath { get; set; }
    public string? DeadLetterPath { get; set; }
    public string? ReasonFilePath { get; set; }
    public string? FailureCode { get; set; }
    public string? FailureReason { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAtUtc { get; set; }
    public List<ReconciliationBreak> Breaks { get; set; } = [];
}

public sealed class ReconciliationBreak
{
    public Guid BreakId { get; set; }
    public Guid? BatchId { get; set; }
    public ReconFileTransferBatch? Batch { get; set; }
    public int StatementLineNumber { get; set; }
    public string ExternalReference { get; set; } = string.Empty;
    public ReconBreakType BreakType { get; set; }
    public ReconBreakStatus Status { get; set; }
    public decimal ExpectedAmount { get; set; }
    public decimal? ObservedLedgerAmount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string Detail { get; set; } = string.Empty;
    public string? ResolutionNote { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? ResolvedAtUtc { get; set; }
}
