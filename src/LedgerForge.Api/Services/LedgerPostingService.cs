using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using LedgerForge.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LedgerForge.Api.Services;

public sealed class LedgerPostingService(
    LedgerForgeDbContext db,
    LedgerMetrics metrics,
    LedgerWriteGate writeGate)
{
    private const string PostTxScope = "POST /api/v1/ledger/transactions";

    public async Task<IResult> ListAccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts
            .AsNoTracking()
            .OrderBy(a => a.Code)
            .Select(a => new AccountResponse(
                a.AccountId,
                a.Code,
                a.Name,
                a.AccountType,
                a.Currency,
                a.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return Results.Ok(accounts);
    }

    public async Task<IResult> GetAccountAsync(
        Guid accountId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var account = await db.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.AccountId == accountId, cancellationToken);

        if (account is null)
        {
            metrics.RecordRejection(LedgerErrors.AccountNotFound);
            return LedgerErrors.ToProblem(
                StatusCodes.Status404NotFound,
                LedgerErrors.AccountNotFound,
                "Account Not Found",
                $"Account '{accountId}' does not exist.",
                correlationId);
        }

        return Results.Ok(new AccountResponse(
            account.AccountId,
            account.Code,
            account.Name,
            account.AccountType,
            account.Currency,
            account.CreatedAtUtc));
    }

    public async Task<IResult> GetTransactionAsync(
        Guid transactionId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var transaction = await db.JournalTransactions
            .AsNoTracking()
            .Include(t => t.Entries)
            .FirstOrDefaultAsync(t => t.TransactionId == transactionId, cancellationToken);

        if (transaction is null)
        {
            metrics.RecordRejection(LedgerErrors.TransactionNotFound);
            return LedgerErrors.ToProblem(
                StatusCodes.Status404NotFound,
                LedgerErrors.TransactionNotFound,
                "Transaction Not Found",
                $"Transaction '{transactionId}' does not exist.",
                correlationId);
        }

        var totalDebits = transaction.Entries
            .Where(e => e.Direction == EntryDirection.Debit)
            .Sum(e => e.Amount);
        var totalCredits = transaction.Entries
            .Where(e => e.Direction == EntryDirection.Credit)
            .Sum(e => e.Amount);

        var response = new TransactionResponse(
            transaction.TransactionId,
            transaction.Reference,
            transaction.Description,
            transaction.Currency,
            transaction.IdempotencyKey,
            transaction.ValueDateUtc,
            transaction.PostedAtUtc,
            transaction.CorrelationId,
            totalDebits,
            totalCredits,
            false,
            transaction.Entries
                .OrderBy(e => e.CreatedAtUtc)
                .ThenBy(e => e.EntryId)
                .Select(e => new LedgerEntryResponse(e.EntryId, e.AccountId, e.Direction, e.Amount))
                .ToList());

        return Results.Ok(response);
    }

    public async Task<IResult> ListAuditEventsAsync(int limit, CancellationToken cancellationToken)
    {
        var clamped = Math.Clamp(limit <= 0 ? 50 : limit, 1, 200);
        var events = await db.AuditEvents
            .AsNoTracking()
            .OrderBy(e => e.SequenceNumber)
            .Take(clamped)
            .Select(e => new AuditEventResponse(
                e.SequenceNumber,
                e.AuditEventId,
                e.OccurredAtUtc,
                e.EventType,
                e.Actor,
                e.CorrelationId,
                e.EntityType,
                e.EntityId,
                e.PreviousHash,
                e.EntryHash))
            .ToListAsync(cancellationToken);

        return Results.Ok(events);
    }

    public async Task<IResult> CreateAccountAsync(
        CreateAccountRequest request,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var code = (request.Code ?? string.Empty).Trim().ToUpperInvariant();
        var name = (request.Name ?? string.Empty).Trim();
        var currency = (request.Currency ?? string.Empty).Trim().ToUpperInvariant();

        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(name))
        {
            metrics.RecordRejection(LedgerErrors.InvalidAccountRequest);
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.InvalidAccountRequest,
                "Invalid Account Request",
                "Code and Name are required.",
                correlationId);
        }

        if (currency.Length != 3 || !currency.All(char.IsAsciiLetter))
        {
            metrics.RecordRejection(LedgerErrors.CurrencyMismatch);
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.CurrencyMismatch,
                "Invalid Currency Code",
                "Currency must be a 3-letter ISO-4217 code.",
                correlationId);
        }

        await writeGate.WaitAsync(cancellationToken);
        try
        {
            var exists = await db.Accounts.AnyAsync(a => a.Code == code, cancellationToken);
            if (exists)
            {
                metrics.RecordRejection(LedgerErrors.DuplicateAccountCode);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status409Conflict,
                    LedgerErrors.DuplicateAccountCode,
                    "Duplicate Account Code",
                    $"Account code '{code}' already exists.",
                    correlationId);
            }

            var nowUtc = DateTimeOffset.UtcNow;
            var account = new Account
            {
                AccountId = Guid.NewGuid(),
                Code = code,
                Name = name,
                AccountType = request.AccountType,
                Currency = currency,
                CreatedAtUtc = nowUtc,
            };

            await using var tx = await BeginWriteTransactionAsync(cancellationToken);
            db.Accounts.Add(account);
            await AppendAuditEventAsync(
                "ACCOUNT_CREATED",
                "system",
                correlationId,
                "Account",
                account.AccountId.ToString("D"),
                JsonSerializer.Serialize(new { account.Code, account.Name, account.AccountType, account.Currency }),
                nowUtc,
                cancellationToken);

            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            metrics.RecordAccountCreated();

            var response = new AccountResponse(
                account.AccountId,
                account.Code,
                account.Name,
                account.AccountType,
                account.Currency,
                account.CreatedAtUtc);

            return Results.Created($"/api/v1/ledger/accounts/{account.AccountId}", response);
        }
        finally
        {
            writeGate.Release();
        }
    }

    public async Task<IResult> GetAccountBalanceAsync(
        Guid accountId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var account = await db.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.AccountId == accountId, cancellationToken);

        if (account is null)
        {
            metrics.RecordRejection(LedgerErrors.AccountNotFound);
            return LedgerErrors.ToProblem(
                StatusCodes.Status404NotFound,
                LedgerErrors.AccountNotFound,
                "Account Not Found",
                $"Account '{accountId}' does not exist.",
                correlationId);
        }

        var entries = await db.LedgerEntries
            .AsNoTracking()
            .Where(e => e.AccountId == accountId)
            .Select(e => new { e.Direction, e.Amount })
            .ToListAsync(cancellationToken);

        var totalDebits = entries.Where(e => e.Direction == EntryDirection.Debit).Sum(e => e.Amount);
        var totalCredits = entries.Where(e => e.Direction == EntryDirection.Credit).Sum(e => e.Amount);

        var balance = account.AccountType is AccountType.Asset or AccountType.Expense
            ? totalDebits - totalCredits
            : totalCredits - totalDebits;

        return Results.Ok(new AccountBalanceResponse(
            account.AccountId,
            account.Code,
            account.Name,
            account.AccountType,
            account.Currency,
            totalDebits,
            totalCredits,
            balance));
    }

    public async Task<IResult> PostTransactionAsync(
        PostTransactionRequest request,
        string? idempotencyKey,
        string correlationId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            metrics.RecordRejection(LedgerErrors.MissingIdempotencyKey);
            return LedgerErrors.ToProblem(
                StatusCodes.Status400BadRequest,
                LedgerErrors.MissingIdempotencyKey,
                "Missing Idempotency Key",
                "The Idempotency-Key header is required for posting ledger transactions.",
                correlationId);
        }

        var cleanKey = idempotencyKey.Trim();
        var requestHash = ComputeRequestHash(request);

        await writeGate.WaitAsync(cancellationToken);
        try
        {
            var existing = await db.IdempotencyRecords
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    r => r.Scope == PostTxScope && r.IdempotencyKey == cleanKey,
                    cancellationToken);

            if (existing is not null)
            {
                return BuildIdempotencyReplayResult(existing, requestHash, correlationId);
            }

            if (request.ValueDateUtc.Offset != TimeSpan.Zero)
            {
                metrics.RecordRejection(LedgerErrors.NonUtcTimestamp);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status400BadRequest,
                    LedgerErrors.NonUtcTimestamp,
                    "Non-UTC Timestamp",
                    "ValueDateUtc must be expressed in UTC with offset +00:00 (trailing Z).",
                    correlationId);
            }

            var legs = request.Legs ?? [];
            if (legs.Count < 2 ||
                !legs.Any(l => l.Direction == EntryDirection.Debit) ||
                !legs.Any(l => l.Direction == EntryDirection.Credit))
            {
                metrics.RecordRejection(LedgerErrors.InsufficientPostingLegs);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status422UnprocessableEntity,
                    LedgerErrors.InsufficientPostingLegs,
                    "Insufficient Posting Legs",
                    "A double-entry transaction requires at least one debit leg and one credit leg.",
                    correlationId);
            }

            foreach (var leg in legs)
            {
                if (leg.Amount <= 0m || decimal.Round(leg.Amount, 4) != leg.Amount)
                {
                    metrics.RecordRejection(LedgerErrors.InvalidMonetaryAmount);
                    return LedgerErrors.ToProblem(
                        StatusCodes.Status400BadRequest,
                        LedgerErrors.InvalidMonetaryAmount,
                        "Invalid Monetary Amount",
                        "Every leg amount must be strictly positive with at most 4 decimal places.",
                        correlationId);
                }
            }

            var totalDebits = legs.Where(l => l.Direction == EntryDirection.Debit).Sum(l => l.Amount);
            var totalCredits = legs.Where(l => l.Direction == EntryDirection.Credit).Sum(l => l.Amount);
            if (totalDebits != totalCredits)
            {
                metrics.RecordRejection(LedgerErrors.UnbalancedPosting);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status422UnprocessableEntity,
                    LedgerErrors.UnbalancedPosting,
                    "Unbalanced Posting",
                    $"Total debits ({totalDebits}) do not equal total credits ({totalCredits}).",
                    correlationId);
            }

            var txCurrency = (request.Currency ?? string.Empty).Trim().ToUpperInvariant();
            if (txCurrency.Length != 3 || !txCurrency.All(char.IsAsciiLetter))
            {
                metrics.RecordRejection(LedgerErrors.CurrencyMismatch);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status422UnprocessableEntity,
                    LedgerErrors.CurrencyMismatch,
                    "Invalid Currency Code",
                    "Currency must be a 3-letter ISO-4217 code.",
                    correlationId);
            }

            var accountIds = legs.Select(l => l.AccountId).Distinct().ToList();
            var accounts = await db.Accounts
                .AsNoTracking()
                .Where(a => accountIds.Contains(a.AccountId))
                .ToListAsync(cancellationToken);

            if (accounts.Count != accountIds.Count)
            {
                metrics.RecordRejection(LedgerErrors.AccountNotFound);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status404NotFound,
                    LedgerErrors.AccountNotFound,
                    "Account Not Found",
                    "One or more accounts referenced by the posting legs do not exist.",
                    correlationId);
            }

            if (accounts.Any(a => !string.Equals(a.Currency, txCurrency, StringComparison.OrdinalIgnoreCase)))
            {
                metrics.RecordRejection(LedgerErrors.CurrencyMismatch);
                return LedgerErrors.ToProblem(
                    StatusCodes.Status422UnprocessableEntity,
                    LedgerErrors.CurrencyMismatch,
                    "Currency Mismatch",
                    $"All accounts in the posting must match transaction currency '{txCurrency}'.",
                    correlationId);
            }

            var nowUtc = DateTimeOffset.UtcNow;
            var transaction = new JournalTransaction
            {
                TransactionId = Guid.NewGuid(),
                Reference = (request.Reference ?? string.Empty).Trim(),
                Description = (request.Description ?? string.Empty).Trim(),
                Currency = txCurrency,
                IdempotencyKey = cleanKey,
                ValueDateUtc = request.ValueDateUtc,
                PostedAtUtc = nowUtc,
                CorrelationId = correlationId,
                Entries = legs.Select(l => new LedgerEntry
                {
                    EntryId = Guid.NewGuid(),
                    AccountId = l.AccountId,
                    Direction = l.Direction,
                    Amount = l.Amount,
                    CreatedAtUtc = nowUtc,
                }).ToList(),
            };

            var response = new TransactionResponse(
                transaction.TransactionId,
                transaction.Reference,
                transaction.Description,
                transaction.Currency,
                transaction.IdempotencyKey,
                transaction.ValueDateUtc,
                transaction.PostedAtUtc,
                transaction.CorrelationId,
                totalDebits,
                totalCredits,
                false,
                transaction.Entries
                    .Select(e => new LedgerEntryResponse(e.EntryId, e.AccountId, e.Direction, e.Amount))
                    .ToList());

            var responseJson = JsonSerializer.Serialize(response);
            var idempotencyRecord = new IdempotencyRecord
            {
                Id = Guid.NewGuid(),
                Scope = PostTxScope,
                IdempotencyKey = cleanKey,
                RequestHashSha256 = requestHash,
                ResponseStatusCode = StatusCodes.Status201Created,
                ResponseBodyJson = responseJson,
                CreatedAtUtc = nowUtc,
            };

            try
            {
                await using var dbTx = await BeginWriteTransactionAsync(cancellationToken);
                db.JournalTransactions.Add(transaction);
                db.IdempotencyRecords.Add(idempotencyRecord);
                await AppendAuditEventAsync(
                    "TRANSACTION_POSTED",
                    "system",
                    correlationId,
                    "JournalTransaction",
                    transaction.TransactionId.ToString("D"),
                    JsonSerializer.Serialize(new { transaction.Reference, transaction.Currency, totalDebits, totalCredits, legs = legs.Count }),
                    nowUtc,
                    cancellationToken);

                await db.SaveChangesAsync(cancellationToken);
                await dbTx.CommitAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Multi-replica race recovery: reload the winning committed IdempotencyRecord.
                db.ChangeTracker.Clear();
                var winner = await db.IdempotencyRecords
                    .AsNoTracking()
                    .FirstOrDefaultAsync(
                        r => r.Scope == PostTxScope && r.IdempotencyKey == cleanKey,
                        cancellationToken);

                if (winner is not null)
                {
                    return BuildIdempotencyReplayResult(winner, requestHash, correlationId);
                }

                throw;
            }

            metrics.RecordTransactionPosted();
            return Results.Created($"/api/v1/ledger/transactions/{transaction.TransactionId}", response);
        }
        finally
        {
            writeGate.Release();
        }
    }

    private IResult BuildIdempotencyReplayResult(
        IdempotencyRecord existing,
        string requestHash,
        string correlationId)
    {
        if (!string.Equals(existing.RequestHashSha256, requestHash, StringComparison.Ordinal))
        {
            metrics.RecordRejection(LedgerErrors.IdempotencyPayloadMismatch);
            return LedgerErrors.ToProblem(
                StatusCodes.Status409Conflict,
                LedgerErrors.IdempotencyPayloadMismatch,
                "Idempotency Payload Mismatch",
                "The Idempotency-Key was already used with a different request payload.",
                correlationId);
        }

        metrics.RecordIdempotencyReplay();
        var replayed = JsonSerializer.Deserialize<TransactionResponse>(existing.ResponseBodyJson)!;
        return Results.Ok(replayed with { ReplayedFromIdempotency = true });
    }

    private async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginWriteTransactionAsync(
        CancellationToken cancellationToken)
    {
        if (db.Database.IsSqlServer())
        {
            return await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        }

        return await db.Database.BeginTransactionAsync(cancellationToken);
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

    private static string ComputeRequestHash(PostTransactionRequest request)
    {
        var normalizedValueDate = request.ValueDateUtc.Offset == TimeSpan.Zero
            ? request.ValueDateUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture)
            : request.ValueDateUtc.ToString("O", CultureInfo.InvariantCulture);

        var canonicalPayload = new
        {
            Reference = (request.Reference ?? string.Empty).Trim(),
            Description = (request.Description ?? string.Empty).Trim(),
            Currency = (request.Currency ?? string.Empty).Trim().ToUpperInvariant(),
            ValueDateUtc = normalizedValueDate,
            Legs = (request.Legs ?? []).Select(l => new
            {
                AccountId = l.AccountId.ToString("D"),
                Direction = (int)l.Direction,
                Amount = decimal.Round(l.Amount, 4).ToString("0.0000", CultureInfo.InvariantCulture),
            }).ToList(),
        };

        var canonical = JsonSerializer.Serialize(canonicalPayload);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(bytes);
    }
}
