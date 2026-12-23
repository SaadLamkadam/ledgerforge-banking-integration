using LedgerForge.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace LedgerForge.Api.Infrastructure;

public sealed class LedgerForgeDbContext(DbContextOptions<LedgerForgeDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<JournalTransaction> JournalTransactions => Set<JournalTransaction>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(e =>
        {
            e.ToTable("Accounts");
            e.HasKey(x => x.AccountId);
            e.Property(x => x.Code).HasMaxLength(32).IsRequired();
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<JournalTransaction>(e =>
        {
            e.ToTable("JournalTransactions");
            e.HasKey(x => x.TransactionId);
            e.Property(x => x.Reference).HasMaxLength(64).IsRequired();
            e.Property(x => x.Description).HasMaxLength(320).IsRequired();
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasMany(x => x.Entries)
                .WithOne(x => x.Transaction)
                .HasForeignKey(x => x.TransactionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LedgerEntry>(e =>
        {
            e.ToTable("LedgerEntries");
            e.HasKey(x => x.EntryId);
            e.Property(x => x.Amount).HasPrecision(19, 4).IsRequired();
            e.HasOne(x => x.Account)
                .WithMany()
                .HasForeignKey(x => x.AccountId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.AccountId);
            e.HasIndex(x => x.TransactionId);
        });

        modelBuilder.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("IdempotencyRecords");
            e.HasKey(x => x.Id);
            e.Property(x => x.Scope).HasMaxLength(64).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            e.Property(x => x.RequestHashSha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.ResponseBodyJson).IsRequired();
            e.HasIndex(x => new { x.Scope, x.IdempotencyKey }).IsUnique();
        });

        modelBuilder.Entity<AuditEvent>(e =>
        {
            e.ToTable("AuditEvents");
            e.HasKey(x => x.SequenceNumber);
            e.Property(x => x.SequenceNumber).ValueGeneratedOnAdd();
            e.Property(x => x.EventType).HasMaxLength(64).IsRequired();
            e.Property(x => x.Actor).HasMaxLength(128).IsRequired();
            e.Property(x => x.CorrelationId).HasMaxLength(128).IsRequired();
            e.Property(x => x.EntityType).HasMaxLength(64).IsRequired();
            e.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
            e.Property(x => x.PayloadJson).IsRequired();
            e.Property(x => x.PreviousHash).HasMaxLength(64).IsRequired();
            e.Property(x => x.EntryHash).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.AuditEventId).IsUnique();
        });
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceImmutability();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnforceImmutability();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnforceImmutability()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted &&
                entry.Entity is JournalTransaction or LedgerEntry or AuditEvent)
            {
                throw new InvalidOperationException(
                    $"{LedgerErrors.ImmutableLedgerViolation}: {entry.Entity.GetType().Name} is append-only and cannot be modified or deleted.");
            }
        }
    }
}
