using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using LedgerForge.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LedgerForge.Api.Services.Recon;

/// <summary>
/// Statement reconciliation and managed file transfer (MFT) lane built from primitives.
/// Explicitly NOT MOVEit product experience.
/// </summary>
public sealed class ReconBankService(
    LedgerForgeDbContext db,
    LedgerMetrics metrics,
    LedgerWriteGate writeGate,
    ReconMftOptions options,
    ISftpPickupClient pickupClient)
{
    public const string PatternBoundaryNote =
        "MFT pattern from primitives (SFTP pickup, SHA-256 verify, ACK receipt, retry backoff, dead-letter reason file), not MOVEit product experience.";

    public async Task<IResult> StageSyntheticFileAsync(
        StageMftStatementRequest request,
        CancellationToken cancellationToken)
    {
        var safeName = Path.GetFileName((request.FileName ?? string.Empty).Trim());
        if (string.IsNullOrWhiteSpace(safeName) || !safeName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.ReconMalformedStatement,
                "Invalid Statement File Name",
                "Statement file name must end with .csv.",
                Guid.NewGuid().ToString("N"));
        }

        var csvBytes = Encoding.UTF8.GetBytes(request.CsvContent ?? string.Empty);
        var sha = string.IsNullOrWhiteSpace(request.OverrideSha256)
            ? Convert.ToHexStringLower(SHA256.HashData(csvBytes))
            : request.OverrideSha256.Trim().ToLowerInvariant();

        await pickupClient.UploadFileBytesAsync(safeName, csvBytes, cancellationToken);
        await pickupClient.UploadFileBytesAsync($"{safeName}.sha256", Encoding.UTF8.GetBytes(sha), cancellationToken);

        return Results.Created($"/api/v1/recon/batches", new
        {
            fileName = safeName,
            expectedSha256 = sha,
            patternNote = PatternBoundaryNote,
        });
    }

    public async Task<IResult> PollInboxAsync(
        string? fileName,
        string correlationId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> targets = string.IsNullOrWhiteSpace(fileName)
            ? await pickupClient.ListPendingStatementFilesAsync(cancellationToken)
            : [Path.GetFileName(fileName.Trim())];

        var results = new List<ReconBatchResponse>();
        foreach (var target in targets)
        {
            var batch = await ProcessFileWithPickupAsync(
                pickupClient,
                target,
                correlationId,
                delayAsync: (_, delay, ct) => Task.Delay(delay, ct),
                cancellationToken);
            results.Add(batch);
        }

        return Results.Ok(results);
    }

    public async Task<ReconBatchResponse> ProcessFileWithPickupAsync(
        ISftpPickupClient client,
        string fileName,
        string correlationId,
        Func<int, TimeSpan, CancellationToken, Task> delayAsync,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(options.AckDirectory);
        Directory.CreateDirectory(options.DeadLetterDirectory);

        var safeName = Path.GetFileName(fileName);
        byte[]? csvBytes = null;
        byte[]? shaBytes = null;
        Exception? lastException = null;
        var attempt = 0;

        for (attempt = 1; attempt <= options.MaxPickupAttempts; attempt++)
        {
            try
            {
                csvBytes = await client.DownloadFileBytesAsync(safeName, cancellationToken);
                shaBytes = await client.DownloadFileBytesAsync($"{safeName}.sha256", cancellationToken);
                lastException = null;
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
                if (attempt < options.MaxPickupAttempts)
                {
                    var backoff = TimeSpan.FromMilliseconds(options.InitialBackoff.TotalMilliseconds * Math.Pow(2, attempt - 1));
                    await delayAsync(attempt, backoff, cancellationToken);
                }
            }
        }

        var nowUtc = DateTimeOffset.UtcNow;
        var batchId = Guid.NewGuid();

        if (lastException is not null || csvBytes is null || shaBytes is null)
        {
            var reasonPath = Path.Combine(options.DeadLetterDirectory, $"{safeName}.{batchId:N}.reason.json");
            await WriteReasonFileAsync(
                reasonPath,
                batchId,
                safeName,
                string.Empty,
                string.Empty,
                LedgerErrors.ReconPickupExhausted,
                $"SFTP pickup failed after {options.MaxPickupAttempts} attempts: {lastException?.Message}",
                correlationId,
                nowUtc,
                cancellationToken);

            var deadBatch = new ReconFileTransferBatch
            {
                BatchId = batchId,
                FileName = safeName,
                ExpectedSha256 = string.Empty,
                ComputedSha256 = string.Empty,
                Status = ReconBatchStatus.DeadLettered,
                AttemptCount = options.MaxPickupAttempts,
                ReasonFilePath = reasonPath,
                FailureCode = LedgerErrors.ReconPickupExhausted,
                FailureReason = $"SFTP pickup failed after {options.MaxPickupAttempts} attempts.",
                CorrelationId = correlationId,
                ProcessedAtUtc = nowUtc,
            };

            await PersistBatchAndAuditAsync(deadBatch, [], "MFT_PICKUP_DEADLETTERED", cancellationToken);
            metrics.RecordReconDeadLettered();
            metrics.RecordRejection(LedgerErrors.ReconPickupExhausted);
            return ToResponse(deadBatch);
        }

        var expectedSha = Encoding.UTF8.GetString(shaBytes).Trim().Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();
        var computedSha = Convert.ToHexStringLower(SHA256.HashData(csvBytes));

        if (!string.Equals(expectedSha, computedSha, StringComparison.Ordinal))
        {
            var dlqPath = Path.Combine(options.DeadLetterDirectory, $"{safeName}.{batchId:N}");
            var reasonPath = $"{dlqPath}.reason.json";
            await File.WriteAllBytesAsync(dlqPath, csvBytes, cancellationToken);
            await WriteReasonFileAsync(
                reasonPath,
                batchId,
                safeName,
                expectedSha,
                computedSha,
                LedgerErrors.ReconChecksumMismatch,
                "SHA-256 checksum mismatch prior to processing. File quarantined.",
                correlationId,
                nowUtc,
                cancellationToken);

            await client.ArchiveRemoteFileAsync(safeName, cancellationToken);

            var mismatchBatch = new ReconFileTransferBatch
            {
                BatchId = batchId,
                FileName = safeName,
                ExpectedSha256 = expectedSha,
                ComputedSha256 = computedSha,
                Status = ReconBatchStatus.DeadLettered,
                AttemptCount = attempt,
                DeadLetterPath = dlqPath,
                ReasonFilePath = reasonPath,
                FailureCode = LedgerErrors.ReconChecksumMismatch,
                FailureReason = "SHA-256 checksum mismatch prior to processing.",
                CorrelationId = correlationId,
                ProcessedAtUtc = nowUtc,
            };

            await PersistBatchAndAuditAsync(mismatchBatch, [], "MFT_CHECKSUM_REJECTED", cancellationToken);
            metrics.RecordReconDeadLettered();
            metrics.RecordRejection(LedgerErrors.ReconChecksumMismatch);
            return ToResponse(mismatchBatch);
        }

        var (parseOk, lines, parseError) = ParseStatementCsv(Encoding.UTF8.GetString(csvBytes));
        if (!parseOk)
        {
            var dlqPath = Path.Combine(options.DeadLetterDirectory, $"{safeName}.{batchId:N}");
            var reasonPath = $"{dlqPath}.reason.json";
            await File.WriteAllBytesAsync(dlqPath, csvBytes, cancellationToken);
            await WriteReasonFileAsync(
                reasonPath,
                batchId,
                safeName,
                expectedSha,
                computedSha,
                LedgerErrors.ReconMalformedStatement,
                parseError ?? "Malformed CSV statement.",
                correlationId,
                nowUtc,
                cancellationToken);

            await client.ArchiveRemoteFileAsync(safeName, cancellationToken);

            var malformedBatch = new ReconFileTransferBatch
            {
                BatchId = batchId,
                FileName = safeName,
                ExpectedSha256 = expectedSha,
                ComputedSha256 = computedSha,
                Status = ReconBatchStatus.DeadLettered,
                AttemptCount = attempt,
                DeadLetterPath = dlqPath,
                ReasonFilePath = reasonPath,
                FailureCode = LedgerErrors.ReconMalformedStatement,
                FailureReason = parseError ?? "Malformed CSV statement.",
                CorrelationId = correlationId,
                ProcessedAtUtc = nowUtc,
            };

            await PersistBatchAndAuditAsync(malformedBatch, [], "MFT_STATEMENT_MALFORMED", cancellationToken);
            metrics.RecordReconDeadLettered();
            metrics.RecordRejection(LedgerErrors.ReconMalformedStatement);
            return ToResponse(malformedBatch);
        }

        var refs = lines.Select(l => l.ExternalReference).Distinct(StringComparer.Ordinal).ToList();
        var txMap = await db.JournalTransactions
            .AsNoTracking()
            .Include(t => t.Entries)
            .ThenInclude(e => e.Account)
            .Where(t => refs.Contains(t.Reference))
            .ToDictionaryAsync(t => t.Reference, StringComparer.Ordinal, cancellationToken);

        var matched = 0;
        var breaks = new List<ReconciliationBreak>();

        foreach (var line in lines)
        {
            if (!txMap.TryGetValue(line.ExternalReference, out var tx))
            {
                breaks.Add(new ReconciliationBreak
                {
                    BreakId = Guid.NewGuid(),
                    BatchId = batchId,
                    StatementLineNumber = line.LineNumber,
                    ExternalReference = line.ExternalReference,
                    BreakType = ReconBreakType.MissingInLedger,
                    Status = ReconBreakStatus.Open,
                    ExpectedAmount = line.Amount,
                    ObservedLedgerAmount = null,
                    Currency = line.Currency,
                    Detail = $"No journal transaction found for reference '{line.ExternalReference}'.",
                    CreatedAtUtc = nowUtc,
                });
                continue;
            }

            if (!string.Equals(tx.Currency, line.Currency, StringComparison.OrdinalIgnoreCase))
            {
                breaks.Add(new ReconciliationBreak
                {
                    BreakId = Guid.NewGuid(),
                    BatchId = batchId,
                    StatementLineNumber = line.LineNumber,
                    ExternalReference = line.ExternalReference,
                    BreakType = ReconBreakType.CurrencyMismatch,
                    Status = ReconBreakStatus.Open,
                    ExpectedAmount = line.Amount,
                    ObservedLedgerAmount = tx.Entries.FirstOrDefault()?.Amount,
                    Currency = line.Currency,
                    Detail = $"Statement currency '{line.Currency}' differs from ledger currency '{tx.Currency}'.",
                    CreatedAtUtc = nowUtc,
                });
                continue;
            }

            var matchingEntry = tx.Entries.FirstOrDefault(e =>
                e.Account is not null &&
                string.Equals(e.Account.Code, line.AccountCode, StringComparison.OrdinalIgnoreCase));

            if (matchingEntry is null)
            {
                breaks.Add(new ReconciliationBreak
                {
                    BreakId = Guid.NewGuid(),
                    BatchId = batchId,
                    StatementLineNumber = line.LineNumber,
                    ExternalReference = line.ExternalReference,
                    BreakType = ReconBreakType.MissingInLedger,
                    Status = ReconBreakStatus.Open,
                    ExpectedAmount = line.Amount,
                    ObservedLedgerAmount = null,
                    Currency = line.Currency,
                    Detail = $"Reference '{line.ExternalReference}' has no leg on account '{line.AccountCode}'.",
                    CreatedAtUtc = nowUtc,
                });
                continue;
            }

            if (matchingEntry.Direction != line.Direction)
            {
                breaks.Add(new ReconciliationBreak
                {
                    BreakId = Guid.NewGuid(),
                    BatchId = batchId,
                    StatementLineNumber = line.LineNumber,
                    ExternalReference = line.ExternalReference,
                    BreakType = ReconBreakType.DirectionMismatch,
                    Status = ReconBreakStatus.Open,
                    ExpectedAmount = line.Amount,
                    ObservedLedgerAmount = matchingEntry.Amount,
                    Currency = line.Currency,
                    Detail = $"Expected direction '{line.Direction}' but ledger has '{matchingEntry.Direction}'.",
                    CreatedAtUtc = nowUtc,
                });
                continue;
            }

            if (matchingEntry.Amount != line.Amount)
            {
                breaks.Add(new ReconciliationBreak
                {
                    BreakId = Guid.NewGuid(),
                    BatchId = batchId,
                    StatementLineNumber = line.LineNumber,
                    ExternalReference = line.ExternalReference,
                    BreakType = ReconBreakType.AmountMismatch,
                    Status = ReconBreakStatus.Open,
                    ExpectedAmount = line.Amount,
                    ObservedLedgerAmount = matchingEntry.Amount,
                    Currency = line.Currency,
                    Detail = $"Statement amount {line.Amount} differs from ledger amount {matchingEntry.Amount}.",
                    CreatedAtUtc = nowUtc,
                });
                continue;
            }

            matched++;
        }

        var ackPath = Path.Combine(options.AckDirectory, $"{safeName}.{batchId:N}.ack.json");
        var ackPayload = new
        {
            batchId,
            fileName = safeName,
            sha256 = computedSha,
            totalLines = lines.Count,
            matchedCount = matched,
            breakCount = breaks.Count,
            acknowledgedAtUtc = nowUtc,
            correlationId,
            patternBoundary = PatternBoundaryNote,
        };
        await File.WriteAllTextAsync(ackPath, JsonSerializer.Serialize(ackPayload, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
        await client.ArchiveRemoteFileAsync(safeName, cancellationToken);

        var completedBatch = new ReconFileTransferBatch
        {
            BatchId = batchId,
            FileName = safeName,
            ExpectedSha256 = expectedSha,
            ComputedSha256 = computedSha,
            Status = ReconBatchStatus.Completed,
            AttemptCount = attempt,
            TotalLines = lines.Count,
            MatchedCount = matched,
            BreakCount = breaks.Count,
            AckReceiptPath = ackPath,
            CorrelationId = correlationId,
            ProcessedAtUtc = nowUtc,
        };

        await PersistBatchAndAuditAsync(completedBatch, breaks, "MFT_FILE_RECONCILED", cancellationToken);
        metrics.RecordReconBatchCompleted();
        metrics.RecordReconBreaksOpened(breaks.Count);
        return ToResponse(completedBatch);
    }

    public async Task<IResult> ListBatchesAsync(CancellationToken cancellationToken)
    {
        var batches = (await db.ReconFileTransferBatches
            .AsNoTracking()
            .ToListAsync(cancellationToken))
            .OrderByDescending(b => b.ProcessedAtUtc)
            .Take(100)
            .ToList();
        return Results.Ok(batches.Select(ToResponse).ToList());
    }

    public async Task<IResult> GetBatchAsync(Guid batchId, string correlationId, CancellationToken cancellationToken)
    {
        var batch = await db.ReconFileTransferBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.BatchId == batchId, cancellationToken);
        return batch is null
            ? LedgerErrors.ToProblem(StatusCodes.Status404NotFound, LedgerErrors.ReconBreakNotFound, "Batch Not Found", $"Batch '{batchId}' not found.", correlationId)
            : Results.Ok(ToResponse(batch));
    }

    public async Task<IResult> ListBreaksAsync(string? status, CancellationToken cancellationToken)
    {
        var query = db.ReconciliationBreaks.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<ReconBreakStatus>(status, ignoreCase: true, out var parsed))
        {
            query = query.Where(b => b.Status == parsed);
        }

        var list = (await query.ToListAsync(cancellationToken))
            .OrderByDescending(b => b.CreatedAtUtc)
            .Take(200)
            .ToList();
        return Results.Ok(list.Select(ToBreakResponse).ToList());
    }

    public async Task<IResult> ResolveBreakAsync(
        Guid breakId,
        ResolveBreakRequest request,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var note = (request.ResolutionNote ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(note))
        {
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.ReconBreakNotFound,
                "Invalid Resolution Note",
                "ResolutionNote is required.",
                correlationId);
        }

        await writeGate.WaitAsync(cancellationToken);
        try
        {
            var brk = await db.ReconciliationBreaks.FirstOrDefaultAsync(b => b.BreakId == breakId, cancellationToken);
            if (brk is null)
            {
                return LedgerErrors.ToProblem(
                    StatusCodes.Status404NotFound,
                    LedgerErrors.ReconBreakNotFound,
                    "Break Not Found",
                    $"Break '{breakId}' does not exist.",
                    correlationId);
            }

            var nowUtc = DateTimeOffset.UtcNow;
            brk.Status = ReconBreakStatus.Resolved;
            brk.ResolutionNote = note;
            brk.ResolvedAtUtc = nowUtc;

            await using var tx = db.Database.IsSqlServer()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : await db.Database.BeginTransactionAsync(cancellationToken);

            await AppendAuditEventAsync(
                "RECON_BREAK_RESOLVED",
                "system",
                correlationId,
                "ReconciliationBreak",
                brk.BreakId.ToString("D"),
                JsonSerializer.Serialize(new { brk.ExternalReference, brk.BreakType, note }),
                nowUtc,
                cancellationToken);

            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return Results.Ok(ToBreakResponse(brk));
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task PersistBatchAndAuditAsync(
        ReconFileTransferBatch batch,
        List<ReconciliationBreak> breaks,
        string eventType,
        CancellationToken cancellationToken)
    {
        await writeGate.WaitAsync(cancellationToken);
        try
        {
            await using var tx = db.Database.IsSqlServer()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : await db.Database.BeginTransactionAsync(cancellationToken);

            db.ReconFileTransferBatches.Add(batch);
            if (breaks.Count > 0)
            {
                db.ReconciliationBreaks.AddRange(breaks);
            }

            await AppendAuditEventAsync(
                eventType,
                "mft-worker",
                batch.CorrelationId,
                "ReconFileTransferBatch",
                batch.BatchId.ToString("D"),
                JsonSerializer.Serialize(new { batch.FileName, batch.Status, batch.AttemptCount, batch.MatchedCount, batch.BreakCount, batch.FailureCode }),
                batch.ProcessedAtUtc,
                cancellationToken);

            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        finally
        {
            writeGate.Release();
        }
    }

    private async Task AppendAuditEventAsync(
        string eventType,
        string actor,
        string correlationId,
        string entityType,
        string entityId,
        string payloadJson,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        var previousHash = await db.AuditEvents
            .AsNoTracking()
            .OrderByDescending(x => x.SequenceNumber)
            .Select(x => x.EntryHash)
            .FirstOrDefaultAsync(cancellationToken) ?? AuditChainVerifier.GenesisHash;

        var eventId = Guid.NewGuid();
        var entryHash = AuditChainVerifier.ComputeEntryHash(
            previousHash,
            eventId,
            occurredAtUtc,
            eventType,
            actor,
            correlationId,
            entityType,
            entityId,
            payloadJson);

        db.AuditEvents.Add(new AuditEvent
        {
            AuditEventId = eventId,
            OccurredAtUtc = occurredAtUtc,
            EventType = eventType,
            Actor = actor,
            CorrelationId = correlationId,
            EntityType = entityType,
            EntityId = entityId,
            PayloadJson = payloadJson,
            PreviousHash = previousHash,
            EntryHash = entryHash,
        });
    }

    private static async Task WriteReasonFileAsync(
        string path,
        Guid batchId,
        string fileName,
        string expectedSha256,
        string computedSha256,
        string errorCode,
        string reason,
        string correlationId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        var payload = new
        {
            batchId,
            fileName,
            expectedSha256,
            computedSha256,
            errorCode,
            reason,
            correlationId,
            occurredAtUtc,
            patternBoundary = PatternBoundaryNote,
        };
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }), cancellationToken);
    }

    private static (bool Ok, List<ParsedStatementLine> Lines, string? Error) ParseStatementCsv(string csvContent)
    {
        var lines = new List<ParsedStatementLine>();
        var rawLines = csvContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (rawLines.Length < 2)
        {
            return (false, lines, "Statement file must include a header row and at least one data row.");
        }

        for (var i = 1; i < rawLines.Length; i++)
        {
            var cols = rawLines[i].Split(',');
            if (cols.Length != 6)
            {
                return (false, lines, $"Line {i + 1} must have exactly 6 comma-separated columns.");
            }

            var extRef = cols[0].Trim();
            var accountCode = cols[1].Trim().ToUpperInvariant();
            if (!Enum.TryParse<EntryDirection>(cols[2].Trim(), ignoreCase: true, out var direction))
            {
                return (false, lines, $"Line {i + 1} has invalid direction '{cols[2]}'.");
            }

            if (!decimal.TryParse(cols[3].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) ||
                amount <= 0m ||
                decimal.Round(amount, 4) != amount)
            {
                return (false, lines, $"Line {i + 1} has invalid monetary amount '{cols[3]}'.");
            }

            var currency = cols[4].Trim().ToUpperInvariant();
            if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
            {
                return (false, lines, $"Line {i + 1} has invalid currency '{cols[4]}'.");
            }

            if (!DateTimeOffset.TryParse(cols[5].Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var valueDateUtc) ||
                valueDateUtc.Offset != TimeSpan.Zero)
            {
                return (false, lines, $"Line {i + 1} ValueDateUtc '{cols[5]}' must be explicit UTC (+00:00 / Z).");
            }

            lines.Add(new ParsedStatementLine(i + 1, extRef, accountCode, direction, amount, currency, valueDateUtc));
        }

        return (true, lines, null);
    }

    private static ReconBatchResponse ToResponse(ReconFileTransferBatch b) =>
        new(
            b.BatchId,
            b.FileName,
            b.ExpectedSha256,
            b.ComputedSha256,
            b.Status,
            b.AttemptCount,
            b.TotalLines,
            b.MatchedCount,
            b.BreakCount,
            b.AckReceiptPath,
            b.DeadLetterPath,
            b.ReasonFilePath,
            b.FailureCode,
            b.FailureReason,
            b.CorrelationId,
            b.ProcessedAtUtc,
            PatternBoundaryNote);

    private static ReconBreakResponse ToBreakResponse(ReconciliationBreak b) =>
        new(
            b.BreakId,
            b.BatchId,
            b.StatementLineNumber,
            b.ExternalReference,
            b.BreakType,
            b.Status,
            b.ExpectedAmount,
            b.ObservedLedgerAmount,
            b.Currency,
            b.Detail,
            b.ResolutionNote,
            b.CreatedAtUtc,
            b.ResolvedAtUtc);

    private sealed record ParsedStatementLine(
        int LineNumber,
        string ExternalReference,
        string AccountCode,
        EntryDirection Direction,
        decimal Amount,
        string Currency,
        DateTimeOffset ValueDateUtc);
}
