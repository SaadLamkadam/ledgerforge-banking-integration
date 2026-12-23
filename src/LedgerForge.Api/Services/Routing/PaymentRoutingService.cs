using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using LedgerForge.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LedgerForge.Api.Services.Routing;

/// <summary>
/// Canonical payment routing layer implementing Enterprise Integration Patterns (EIP)
/// from primitives (adapters, content-based router, idempotent consumer, correlation IDs).
/// Explicitly NOT a named ESB product.
/// </summary>
public sealed class PaymentRoutingService(
    LedgerForgeDbContext db,
    LedgerMetrics metrics,
    LedgerWriteGate writeGate,
    StructuredLogBuffer logBuffer,
    ILogger<PaymentRoutingService> logger)
{
    public const string PatternBoundaryNote =
        "Enterprise integration patterns (EIP) built from primitives (canonical message, channel adapters, content-based router, idempotent consumer), not a named ESB product.";

    public async Task<IResult> RouteSepaAsync(
        SepaPaymentInputRequest request,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var (ok, canonical, error) = PaymentAdapters.FromSepa(request, correlationId);
        if (!ok || canonical is null)
        {
            metrics.RecordRejection(LedgerErrors.InvalidSepaPayload);
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.InvalidSepaPayload,
                "Invalid SEPA Payment Payload",
                error ?? "Invalid SEPA input.",
                correlationId);
        }

        return await RouteCanonicalAsync(canonical, cancellationToken);
    }

    public async Task<IResult> RouteCardAsync(
        CardPaymentInputRequest request,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var (ok, canonical, error) = PaymentAdapters.FromCard(request, correlationId);
        if (!ok || canonical is null)
        {
            metrics.RecordRejection(LedgerErrors.InvalidCardPayload);
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.InvalidCardPayload,
                "Invalid Card Payment Payload",
                error ?? "Invalid card input.",
                correlationId);
        }

        return await RouteCanonicalAsync(canonical, cancellationToken);
    }

    public async Task<IResult> ListRoutedMessagesAsync(CancellationToken cancellationToken)
    {
        var records = (await db.RoutedPaymentRecords
            .AsNoTracking()
            .ToListAsync(cancellationToken))
            .OrderByDescending(r => r.ProcessedAtUtc)
            .Take(100)
            .ToList();
        return Results.Ok(records.Select(ToResponse).ToList());
    }

    public async Task<IResult> GetRoutedMessageAsync(
        Guid routingId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var record = await db.RoutedPaymentRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.RoutingId == routingId, cancellationToken);

        return record is null
            ? LedgerErrors.ToProblem(
                StatusCodes.Status404NotFound,
                LedgerErrors.TransactionNotFound,
                "Routed Message Not Found",
                $"Routed payment '{routingId}' does not exist.",
                correlationId)
            : Results.Ok(ToResponse(record));
    }

    public async Task<IResult> ListFraudHoldsAsync(CancellationToken cancellationToken)
    {
        var records = (await db.RoutedPaymentRecords
            .AsNoTracking()
            .Where(r => r.Destination == RoutingDestination.FraudHoldQueue)
            .ToListAsync(cancellationToken))
            .OrderByDescending(r => r.ProcessedAtUtc)
            .Take(100)
            .ToList();
        return Results.Ok(records.Select(ToResponse).ToList());
    }

    private async Task<IResult> RouteCanonicalAsync(
        CanonicalPaymentMessage msg,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var payloadHash = ComputeCanonicalHash(msg);

        await writeGate.WaitAsync(cancellationToken);
        try
        {
            var existing = await db.RoutedPaymentRecords
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Channel == msg.Channel && r.MessageId == msg.MessageId, cancellationToken);

            if (existing is not null)
            {
                if (!string.Equals(existing.PayloadHashSha256, payloadHash, StringComparison.Ordinal))
                {
                    metrics.RecordRejection(LedgerErrors.RoutingMessageConflict);
                    return LedgerErrors.ToProblem(
                        StatusCodes.Status409Conflict,
                        LedgerErrors.RoutingMessageConflict,
                        "Routing Message Conflict",
                        "MessageId was already processed with a different payload hash.",
                        msg.CorrelationId);
                }

                var replayed = JsonSerializer.Deserialize<PaymentRoutingResponse>(existing.ResponseBodyJson)!;
                metrics.RecordIdempotencyReplay();
                sw.Stop();
                RecordLog("INFO", "ROUTING_REPLAYED", msg, existing.Destination, existing.RuleMatched, sw.ElapsedMilliseconds);
                return Results.Ok(replayed with { ReplayedFromIdempotency = true });
            }

            var nowUtc = DateTimeOffset.UtcNow;
            var routingId = Guid.NewGuid();
            RoutingDestination destination;
            string ruleMatched;
            Guid? ledgerTxId = null;
            Guid? reconBreakId = null;
            string auditEventType;

            await using var tx = db.Database.IsSqlServer()
                ? await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                : await db.Database.BeginTransactionAsync(cancellationToken);

            // Rule 1: Fraud Hold checks
            if (msg.Amount >= 10_000m || msg.RiskSignalScore >= 75 || msg.DebtorCountryIso2 is "XX" or "ZZ" || msg.CreditorCountryIso2 is "XX" or "ZZ")
            {
                destination = RoutingDestination.FraudHoldQueue;
                ruleMatched = msg.Amount >= 10_000m
                    ? "HIGH_VALUE_THRESHOLD"
                    : msg.DebtorCountryIso2 is "XX" or "ZZ" || msg.CreditorCountryIso2 is "XX" or "ZZ"
                        ? "BLOCKED_SYNTHETIC_COUNTRY"
                        : "HIGH_RISK_SIGNAL_SCORE";
                auditEventType = "PAYMENT_ROUTED_FRAUD_HOLD";
            }
            else
            {
                var debtor = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Code == msg.DebtorAccountCode, cancellationToken);
                var creditor = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Code == msg.CreditorAccountCode, cancellationToken);

                // Rule 2: Breaks Exception Queue if accounts missing or currency mismatch
                if (debtor is null || creditor is null ||
                    !string.Equals(debtor.Currency, msg.Currency, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(creditor.Currency, msg.Currency, StringComparison.OrdinalIgnoreCase))
                {
                    destination = RoutingDestination.BreaksExceptionQueue;
                    ruleMatched = debtor is null || creditor is null ? "MISSING_LEDGER_ACCOUNT" : "ACCOUNT_CURRENCY_MISMATCH";
                    auditEventType = "PAYMENT_ROUTED_BREAKS_QUEUE";
                    var brk = new ReconciliationBreak
                    {
                        BreakId = Guid.NewGuid(),
                        BatchId = null,
                        StatementLineNumber = 0,
                        ExternalReference = msg.EndToEndReference,
                        BreakType = debtor is null || creditor is null ? ReconBreakType.MissingInLedger : ReconBreakType.CurrencyMismatch,
                        Status = ReconBreakStatus.Open,
                        ExpectedAmount = msg.Amount,
                        ObservedLedgerAmount = null,
                        Currency = msg.Currency,
                        Detail = $"Routing exception ({ruleMatched}) for message '{msg.MessageId}'.",
                        CreatedAtUtc = nowUtc,
                    };
                    db.ReconciliationBreaks.Add(brk);
                    reconBreakId = brk.BreakId;
                }
                else
                {
                    // Rule 3: Happy path double-entry ledger posting
                    destination = RoutingDestination.LedgerPosted;
                    ruleMatched = "STANDARD_BALANCED_LEDGER_POST";
                    auditEventType = "PAYMENT_ROUTED_TO_LEDGER";

                    var journalTx = new JournalTransaction
                    {
                        TransactionId = Guid.NewGuid(),
                        Reference = msg.EndToEndReference,
                        Description = $"Routed {msg.Channel} message {msg.MessageId}",
                        Currency = msg.Currency,
                        IdempotencyKey = $"route:{msg.Channel}:{msg.MessageId}",
                        ValueDateUtc = msg.ValueDateUtc,
                        PostedAtUtc = nowUtc,
                        CorrelationId = msg.CorrelationId,
                        Entries =
                        [
                            new LedgerEntry
                            {
                                EntryId = Guid.NewGuid(),
                                AccountId = debtor.AccountId,
                                Direction = EntryDirection.Debit,
                                Amount = msg.Amount,
                                CreatedAtUtc = nowUtc,
                            },
                            new LedgerEntry
                            {
                                EntryId = Guid.NewGuid(),
                                AccountId = creditor.AccountId,
                                Direction = EntryDirection.Credit,
                                Amount = msg.Amount,
                                CreatedAtUtc = nowUtc,
                            },
                        ],
                    };
                    db.JournalTransactions.Add(journalTx);
                    ledgerTxId = journalTx.TransactionId;
                    metrics.RecordTransactionPosted();
                }
            }

            var response = new PaymentRoutingResponse(
                routingId,
                msg.MessageId,
                msg.Channel,
                msg.EndToEndReference,
                msg.Amount,
                msg.Currency,
                destination,
                ruleMatched,
                ledgerTxId,
                reconBreakId,
                msg.CorrelationId,
                nowUtc,
                false,
                PatternBoundaryNote);

            var record = new RoutedPaymentRecord
            {
                RoutingId = routingId,
                MessageId = msg.MessageId,
                Channel = msg.Channel,
                PayloadHashSha256 = payloadHash,
                EndToEndReference = msg.EndToEndReference,
                Amount = msg.Amount,
                Currency = msg.Currency,
                ValueDateUtc = msg.ValueDateUtc,
                Destination = destination,
                RuleMatched = ruleMatched,
                LedgerTransactionId = ledgerTxId,
                ReconBreakId = reconBreakId,
                CorrelationId = msg.CorrelationId,
                ProcessedAtUtc = nowUtc,
                ResponseBodyJson = JsonSerializer.Serialize(response),
            };
            db.RoutedPaymentRecords.Add(record);

            await AppendAuditEventAsync(
                auditEventType,
                "eip-router",
                msg.CorrelationId,
                "RoutedPaymentRecord",
                routingId.ToString("D"),
                JsonSerializer.Serialize(new { msg.Channel, msg.MessageId, destination, ruleMatched, ledgerTxId, reconBreakId }),
                nowUtc,
                cancellationToken);

            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            metrics.RecordPaymentRouted(destination);
            sw.Stop();
            RecordLog("INFO", auditEventType, msg, destination, ruleMatched, sw.ElapsedMilliseconds);

            return Results.Created($"/api/v1/routing/messages/{routingId}", response);
        }
        finally
        {
            writeGate.Release();
        }
    }

    private void RecordLog(
        string level,
        string eventName,
        CanonicalPaymentMessage msg,
        RoutingDestination destination,
        string ruleMatched,
        long durationMs)
    {
        var entry = new StructuredLogEntry(
            DateTimeOffset.UtcNow,
            level,
            eventName,
            msg.CorrelationId,
            msg.MessageId,
            msg.Channel.ToString(),
            destination.ToString(),
            ruleMatched,
            durationMs);
        logBuffer.Add(entry);
        logger.LogInformation(
            "Event={EventName} CorrelationId={CorrelationId} MessageId={MessageId} Channel={Channel} Destination={Destination} Rule={RuleMatched} DurationMs={DurationMs}",
            eventName,
            msg.CorrelationId,
            msg.MessageId,
            msg.Channel,
            destination,
            ruleMatched,
            durationMs);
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

    private static string ComputeCanonicalHash(CanonicalPaymentMessage msg)
    {
        var canonical = string.Join(
            '|',
            msg.Channel.ToString(),
            msg.MessageId,
            msg.EndToEndReference,
            decimal.Round(msg.Amount, 4).ToString("0.0000", CultureInfo.InvariantCulture),
            msg.Currency.ToUpperInvariant(),
            msg.ValueDateUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture),
            msg.DebtorAccountCode,
            msg.CreditorAccountCode);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static PaymentRoutingResponse ToResponse(RoutedPaymentRecord r) =>
        new(
            r.RoutingId,
            r.MessageId,
            r.Channel,
            r.EndToEndReference,
            r.Amount,
            r.Currency,
            r.Destination,
            r.RuleMatched,
            r.LedgerTransactionId,
            r.ReconBreakId,
            r.CorrelationId,
            r.ProcessedAtUtc,
            false,
            PatternBoundaryNote);
}
