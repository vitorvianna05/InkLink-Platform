using InkLink.Engagements.Application.Payments;
using InkLink.Engagements.Domain;
using Microsoft.EntityFrameworkCore;

namespace InkLink.Engagements.Infrastructure.Persistence;

public sealed class PaymentInbox
{
    public Guid Id { get; set; }
    public Guid ChargeId { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; set; }
}

public sealed class EfPaymentReceiptStore(EngagementsDbContext db) : IPaymentReceiptStore
{
    public async Task ApplyAsync(PaymentEnvelope envelope, string fingerprint, Action<Engagement, Proposal?> apply, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var engagement = await db.Engagements.FromSqlInterpolated($"SELECT * FROM engagements.engagements WHERE \"Id\" = {envelope.Data.EngagementId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken) ?? throw new InvalidEngagementData("engagement", "Unknown engagement.");
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO engagements.payment_inbox ("Id", "ChargeId", "Type", "Fingerprint", "ProcessedAt")
            VALUES ({envelope.MessageId}, {envelope.Data.ChargeId}, {envelope.Type}, {fingerprint}, {DateTimeOffset.UtcNow})
            ON CONFLICT ("Id") DO NOTHING
            """, cancellationToken);
        if (inserted == 0)
        {
            var previous = await db.PaymentInbox.AsNoTracking().SingleAsync(e => e.Id == envelope.MessageId, cancellationToken);
            if (previous.Fingerprint != fingerprint) throw new InvalidEngagementData("event", "Event identifier reused with different content.");
            await transaction.CommitAsync(cancellationToken);
            return;
        }
        var proposal = await db.Proposals.SingleOrDefaultAsync(p => p.EngagementId == engagement.Id && p.Id == envelope.Data.ProposalId, cancellationToken);
        apply(engagement, proposal);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
