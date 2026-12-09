using InkLink.Payments.Domain;
using Microsoft.EntityFrameworkCore;

namespace InkLink.Payments.Infrastructure.Persistence;

public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : DbContext(options)
{
    public DbSet<Charge> Charges => Set<Charge>();
    public DbSet<Recipient> Recipients => Set<Recipient>();
    public DbSet<OutboxEvent> Outbox => Set<OutboxEvent>();
    public DbSet<InboxNotification> Notifications => Set<InboxNotification>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.HasDefaultSchema("payments");
        model.Entity<Recipient>(entity =>
        {
            entity.ToTable("recipients");
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Id).ValueGeneratedNever();
            entity.HasIndex(r => r.ArtistAccountId).IsUnique();
            entity.HasIndex(r => new { r.Provider, r.ExternalId }).IsUnique();
            entity.HasIndex(r => new { r.Status, r.CheckedAt });
            entity.Property(r => r.Provider).HasMaxLength(40).IsRequired();
            entity.Property(r => r.ExternalId).HasMaxLength(120).IsRequired();
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(r => r.DocumentType).HasConversion<string>().HasMaxLength(10);
            entity.Property(r => r.BankCode).HasMaxLength(3).IsRequired();
            entity.Property(r => r.BankAccountLastFour).HasMaxLength(4).IsRequired();
            entity.Property(r => r.RequestFingerprint).HasMaxLength(64).IsRequired();
        });
        model.Entity<Charge>(entity =>
        {
            entity.ToTable("charges", table =>
            {
                table.HasCheckConstraint("ck_split", "\"PlatformFeeCents\" + \"ArtistShareCents\" = \"TotalCents\" AND \"TotalCents\" > 0 AND \"PlatformFeeCents\" >= 0 AND \"ArtistShareCents\" >= 0");
                table.HasCheckConstraint("ck_fee", "\"FeeBasisPoints\" BETWEEN 0 AND 10000");
                table.HasCheckConstraint("ck_participants", "\"ClientId\" <> \"ArtistAccountId\"");
            });
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Id).ValueGeneratedNever();
            entity.HasOne<Recipient>().WithMany().HasForeignKey(c => c.RecipientId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(c => new { c.ClientId, c.RequestKey }).IsUnique();
            // No máximo uma cobrança ativa por proposta, mesmo sob concorrência.
            entity.HasIndex(c => c.ProposalId).IsUnique().HasFilter("\"Status\" IN ('Processing', 'Pending')").HasDatabaseName("IX_charges_active_proposal");
            entity.HasIndex(c => new { c.EngagementId, c.Id });
            entity.HasIndex(c => c.Code).IsUnique();
            entity.HasIndex(c => new { c.Provider, c.ExternalId }).IsUnique().HasFilter("\"ExternalId\" IS NOT NULL");
            entity.HasIndex(c => new { c.Status, c.CreatedAt });
            entity.HasIndex(c => new { c.Status, c.ExpiresAt });
            entity.HasIndex(c => c.LateRefund).HasFilter("\"LateRefund\" = 'Required'");
            entity.Property(c => c.Method).HasConversion<string>().HasMaxLength(10);
            entity.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.FailureReason).HasConversion<string>().HasMaxLength(30);
            entity.Property(c => c.LateRefund).HasConversion<string>().HasMaxLength(20);
            entity.Property(c => c.Provider).HasMaxLength(40).IsRequired();
            entity.Property(c => c.Code).HasMaxLength(60).IsRequired();
            entity.Property(c => c.ExternalId).HasMaxLength(120);
            entity.Property(c => c.PixCopyPaste).HasMaxLength(1000);
            entity.Property(c => c.CardBrand).HasMaxLength(20);
            entity.Property(c => c.CardLastFour).HasMaxLength(4);
            entity.Property(c => c.Diagnostic).HasMaxLength(200);
            entity.Property(c => c.RequestFingerprint).HasMaxLength(64).IsRequired();
        });
        model.Entity<OutboxEvent>(entity =>
        {
            entity.ToTable("outbox");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.Type).HasMaxLength(120).IsRequired();
            entity.Property(e => e.RoutingKey).HasMaxLength(120).IsRequired();
            entity.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
            entity.Property(e => e.LastError).HasMaxLength(200);
            entity.HasIndex(e => new { e.ChargeId, e.Type }).IsUnique();
            entity.HasIndex(e => new { e.PublishedAt, e.CreatedAt });
        });
        model.Entity<InboxNotification>(entity =>
        {
            entity.ToTable("notification_inbox");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.HasIndex(e => new { e.Provider, e.EventId }).IsUnique();
            entity.HasIndex(e => new { e.ProcessedAt, e.NextAttemptAt });
            entity.Property(e => e.Provider).HasMaxLength(40).IsRequired();
            entity.Property(e => e.EventId).HasMaxLength(120).IsRequired();
            entity.Property(e => e.Kind).HasMaxLength(20).IsRequired();
            entity.Property(e => e.ChargeExternalId).HasMaxLength(120);
            entity.Property(e => e.ChargeCode).HasMaxLength(60);
            entity.Property(e => e.RecipientExternalId).HasMaxLength(120);
            entity.Property(e => e.Outcome).HasMaxLength(60);
            entity.Property(e => e.LastError).HasMaxLength(200);
        });
    }
}

public sealed class InboxNotification
{
    public Guid Id { get; set; }
    public string Provider { get; set; } = string.Empty;
    public string EventId { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string? ChargeExternalId { get; set; }
    public string? ChargeCode { get; set; }
    public string? RecipientExternalId { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public string? Outcome { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? QuarantinedAt { get; set; }
}
