using System.Security.Cryptography;
using System.Text;
using LedgerForge.Api.Contracts;
using LedgerForge.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace LedgerForge.Api.Services;

public sealed class AuditChainVerifier
{
    public const string GenesisHash = "GENESIS";

    public static string ComputeEntryHash(
        string previousHash,
        Guid auditEventId,
        DateTimeOffset occurredAtUtc,
        string eventType,
        string actor,
        string correlationId,
        string entityType,
        string entityId,
        string payloadJson)
    {
        var canonical = string.Join(
            '|',
            previousHash,
            auditEventId.ToString("D"),
            occurredAtUtc.ToUniversalTime().ToString("O"),
            eventType,
            actor,
            correlationId,
            entityType,
            entityId,
            payloadJson);

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(bytes);
    }

    public async Task<AuditVerifyResponse> VerifyAsync(
        LedgerForgeDbContext db,
        CancellationToken cancellationToken)
    {
        var events = await db.AuditEvents
            .AsNoTracking()
            .OrderBy(x => x.SequenceNumber)
            .ToListAsync(cancellationToken);

        var expectedPrevious = GenesisHash;
        var count = 0;

        foreach (var ev in events)
        {
            count++;
            if (!string.Equals(ev.PreviousHash, expectedPrevious, StringComparison.Ordinal))
            {
                return new AuditVerifyResponse(
                    false,
                    count,
                    ev.SequenceNumber,
                    $"PreviousHash mismatch at sequence {ev.SequenceNumber}.");
            }

            var recomputed = ComputeEntryHash(
                ev.PreviousHash,
                ev.AuditEventId,
                ev.OccurredAtUtc,
                ev.EventType,
                ev.Actor,
                ev.CorrelationId,
                ev.EntityType,
                ev.EntityId,
                ev.PayloadJson);

            if (!string.Equals(ev.EntryHash, recomputed, StringComparison.Ordinal))
            {
                return new AuditVerifyResponse(
                    false,
                    count,
                    ev.SequenceNumber,
                    $"EntryHash mismatch at sequence {ev.SequenceNumber}.");
            }

            expectedPrevious = ev.EntryHash;
        }

        return new AuditVerifyResponse(true, count, null, "Audit hash chain verified.");
    }
}
