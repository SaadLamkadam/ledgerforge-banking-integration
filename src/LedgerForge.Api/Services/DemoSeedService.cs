using LedgerForge.Api.Contracts;
using LedgerForge.Api.Domain;
using LedgerForge.Api.Infrastructure;
using LedgerForge.Api.Services.Recon;
using LedgerForge.Api.Services.Routing;
using Microsoft.EntityFrameworkCore;

namespace LedgerForge.Api.Services;

public sealed class DemoSeedService(
    LedgerForgeDbContext db,
    LedgerPostingService ledger,
    ReconBankService recon,
    PaymentRoutingService router)
{
    public async Task<object> SeedAsync(string correlationId, CancellationToken cancellationToken)
    {
        var specs = new[]
        {
            new CreateAccountRequest("MT-CASH-EUR", "Malta Cash Clearing", AccountType.Asset, "EUR"),
            new CreateAccountRequest("MT-SETTLE-EUR", "SEPA Settlement Liability", AccountType.Liability, "EUR"),
            new CreateAccountRequest("MT-CARDS-EUR", "Card Scheme Clearing", AccountType.Asset, "EUR"),
            new CreateAccountRequest("MT-MERCH-EUR", "Merchant Settlement", AccountType.Liability, "EUR"),
        };

        foreach (var spec in specs)
        {
            var exists = await db.Accounts.AnyAsync(a => a.Code == spec.Code, cancellationToken);
            if (!exists)
            {
                await ledger.CreateAccountAsync(spec, correlationId, cancellationToken);
            }
        }

        var cash = await db.Accounts.FirstAsync(a => a.Code == "MT-CASH-EUR", cancellationToken);
        var settle = await db.Accounts.FirstAsync(a => a.Code == "MT-SETTLE-EUR", cancellationToken);

        await ledger.PostTransactionAsync(
            new PostTransactionRequest(
                "DEMO-SEPA-001",
                "Synthetic seeded balanced SEPA transfer",
                "EUR",
                new DateTimeOffset(2026, 12, 23, 12, 0, 0, TimeSpan.Zero),
                [
                    new PostingLegRequest(cash.AccountId, EntryDirection.Debit, 1250.0000m),
                    new PostingLegRequest(settle.AccountId, EntryDirection.Credit, 1250.0000m),
                ]),
            "demo-seed-sepa-001",
            correlationId,
            cancellationToken);

        var hasDemoBatch = await db.ReconFileTransferBatches.AnyAsync(b => b.FileName == "demo-seed-statement.csv", cancellationToken);
        if (!hasDemoBatch)
        {
            var csv = "ExternalReference,AccountCode,Direction,Amount,Currency,ValueDateUtc\n" +
                      "DEMO-SEPA-001,MT-CASH-EUR,Debit,1250.0000,EUR,2026-12-23T12:00:00Z\n" +
                      "DEMO-SEPA-001,MT-CASH-EUR,Debit,1249.5000,EUR,2026-12-23T12:00:00Z\n";
            await recon.StageSyntheticFileAsync(new StageMftStatementRequest("demo-seed-statement.csv", csv), cancellationToken);
            await recon.PollInboxAsync("demo-seed-statement.csv", correlationId, cancellationToken);
        }

        await router.RouteSepaAsync(
            new SepaPaymentInputRequest(
                "DEMO-FRAUD-001",
                "E2E-DEMO-FRAUD-001",
                15000.0000m,
                "EUR",
                new DateTimeOffset(2026, 12, 23, 12, 30, 0, TimeSpan.Zero),
                "MT84MALT011000012345MTLCAST001S",
                "DE89370400440532013000",
                "MT-CASH-EUR",
                "MT-SETTLE-EUR",
                "Synthetic high-value fraud hold demo"),
            correlationId,
            cancellationToken);

        return new
        {
            status = "seeded",
            syntheticDataOnly = true,
            accounts = 4,
            patternNote = "ReconBank uses MFT patterns from primitives (not MOVEit); Routing uses EIP patterns from primitives (not a named ESB).",
        };
    }
}
