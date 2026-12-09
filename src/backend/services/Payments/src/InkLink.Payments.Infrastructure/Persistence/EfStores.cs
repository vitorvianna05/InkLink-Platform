using InkLink.Payments.Application;
using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Notifications;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InkLink.Payments.Infrastructure.Persistence;

public sealed class EfChargeStore(PaymentsDbContext database) : IChargeStore
{
    public Task<Charge?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        database.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<Charge?> FindByRequestAsync(Guid clientId, Guid key, CancellationToken cancellationToken) =>
        database.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.ClientId == clientId && c.RequestKey == key, cancellationToken);

    public Task<Charge?> FindActiveForProposalAsync(Guid proposalId, CancellationToken cancellationToken) =>
        database.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.ProposalId == proposalId
            && (c.Status == ChargeStatus.Processing || c.Status == ChargeStatus.Pending), cancellationToken);

    public async Task<Charge?> FindByProviderAsync(string provider, string? externalId, string? code, CancellationToken cancellationToken)
    {
        if (externalId is not null)
        {
            var byExternal = await database.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.Provider == provider && c.ExternalId == externalId, cancellationToken);
            if (byExternal is not null) return byExternal;
        }
        return code is null ? null : await database.Charges.AsNoTracking().SingleOrDefaultAsync(c => c.Provider == provider && c.Code == code, cancellationToken);
    }

    public async Task<Page<Charge>> ListAsync(Guid engagementId, Guid participant, int limit, Guid? before, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        var query = database.Charges.AsNoTracking().Where(c => c.EngagementId == engagementId && (c.ClientId == participant || c.ArtistAccountId == participant));
        var total = await query.CountAsync(cancellationToken);
        if (before.HasValue) query = query.Where(c => c.Id.CompareTo(before.Value) < 0);
        var items = await query.OrderByDescending(c => c.Id).Take(limit + 1).ToListAsync(cancellationToken);
        return new(items.Take(limit).ToArray(), null, items.Count > limit, total);
    }

    public async Task<Creation<Charge>> AddAsync(Charge charge, CancellationToken cancellationToken)
    {
        database.Charges.Add(charge);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            database.Entry(charge).State = EntityState.Detached;
            return new(charge, true);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            database.ChangeTracker.Clear();
            var previous = await FindByRequestAsync(charge.ClientId, charge.RequestKey, cancellationToken);
            if (previous is not null) return new(previous, false);
            var active = await FindActiveForProposalAsync(charge.ProposalId, cancellationToken);
            if (active is not null) throw PaymentsFailure.Conflict("payments.charge_in_progress", new() { ["activeChargeId"] = active.Id });
            throw;
        }
    }

    public async Task<T> ChangeAsync<T>(Guid id, Func<Charge, ChargeMutation<T>> change, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var charge = await database.Charges.FromSqlInterpolated($"SELECT * FROM payments.charges WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken) ?? throw PaymentsFailure.NotFound();
        var mutation = change(charge);
        foreach (var paymentEvent in mutation.Events)
        {
            if (!await database.Outbox.AnyAsync(o => o.ChargeId == paymentEvent.ChargeId && o.Type == paymentEvent.Type, cancellationToken))
                database.Outbox.Add(OutboxEvent.From(paymentEvent));
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        database.Entry(charge).State = EntityState.Detached;
        return mutation.Result;
    }

    public async Task<IReadOnlyList<Guid>> ReconciliationCandidatesAsync(DateTimeOffset processingBefore, DateTimeOffset pendingUnchangedBefore, DateTimeOffset expiredBefore,
        int limit, CancellationToken cancellationToken) =>
        await database.Charges.AsNoTracking()
            .Where(c => (c.Status == ChargeStatus.Processing && c.CreatedAt < processingBefore)
                || (c.Status == ChargeStatus.Pending && (c.ExpiresAt < expiredBefore || c.UpdatedAt < pendingUnchangedBefore)))
            .OrderBy(c => c.UpdatedAt).Take(limit).Select(c => c.Id).ToArrayAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> LateRefundsAsync(int limit, CancellationToken cancellationToken) =>
        await database.Charges.AsNoTracking().Where(c => c.LateRefund == LateRefund.Required).OrderBy(c => c.UpdatedAt).Take(limit).Select(c => c.Id)
            .ToArrayAsync(cancellationToken);
}

public sealed class EfRecipientStore(PaymentsDbContext database) : IRecipientStore
{
    public Task<Recipient?> FindByArtistAsync(Guid artistAccountId, CancellationToken cancellationToken) =>
        database.Recipients.AsNoTracking().SingleOrDefaultAsync(r => r.ArtistAccountId == artistAccountId, cancellationToken);

    public Task<Recipient?> FindByExternalAsync(string provider, string externalId, CancellationToken cancellationToken) =>
        database.Recipients.AsNoTracking().SingleOrDefaultAsync(r => r.Provider == provider && r.ExternalId == externalId, cancellationToken);

    public async Task<Creation<Recipient>> AddAsync(Recipient recipient, CancellationToken cancellationToken)
    {
        database.Recipients.Add(recipient);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            database.Entry(recipient).State = EntityState.Detached;
            return new(recipient, true);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            database.ChangeTracker.Clear();
            var existing = await FindByArtistAsync(recipient.ArtistAccountId, cancellationToken);
            if (existing is null) throw;
            return new(existing, false);
        }
    }

    public async Task<Recipient?> ObserveAsync(Guid recipientId, RecipientStatus status, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var recipient = await database.Recipients.FromSqlInterpolated($"SELECT * FROM payments.recipients WHERE \"Id\" = {recipientId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (recipient is null) return null;
        recipient.Observe(status, now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        database.Entry(recipient).State = EntityState.Detached;
        return recipient;
    }

    public async Task<IReadOnlyList<Recipient>> AwaitingVerificationAsync(DateTimeOffset checkedBefore, int limit, CancellationToken cancellationToken) =>
        await database.Recipients.AsNoTracking()
            .Where(r => (r.Status == RecipientStatus.Pending || r.Status == RecipientStatus.InReview) && r.CheckedAt < checkedBefore)
            .OrderBy(r => r.CheckedAt).Take(limit).ToArrayAsync(cancellationToken);
}

public sealed class EfNotificationInbox(PaymentsDbContext database) : INotificationInbox
{
    public async Task<bool> ReceiveAsync(string provider, NotificationHint hint, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var inserted = await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO payments.notification_inbox ("Id", "Provider", "EventId", "Kind", "ChargeExternalId", "ChargeCode", "RecipientExternalId", "ReceivedAt", "Attempts")
            VALUES ({Guid.CreateVersion7()}, {provider}, {hint.EventId}, {hint.Kind.ToString()}, {Limit(hint.ChargeExternalId, 120)}, {Limit(hint.ChargeCode, 60)},
                    {Limit(hint.RecipientExternalId, 120)}, {now}, 0)
            ON CONFLICT ("Provider", "EventId") DO NOTHING
            """, cancellationToken);
        return inserted != 0;
    }

    public async Task<IReadOnlyList<ReceivedNotification>> PendingAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken) =>
        await database.Notifications.AsNoTracking()
            .Where(n => n.ProcessedAt == null && n.QuarantinedAt == null && (n.NextAttemptAt == null || n.NextAttemptAt <= now))
            .OrderBy(n => n.ReceivedAt).Take(limit)
            .Select(n => new ReceivedNotification(n.Id, n.Provider, n.EventId, Enum.Parse<NotificationKind>(n.Kind), n.ChargeExternalId, n.ChargeCode, n.RecipientExternalId))
            .ToArrayAsync(cancellationToken);

    public async Task CompleteAsync(Guid id, string outcome, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var notification = await database.Notifications.SingleAsync(n => n.Id == id, cancellationToken);
        notification.ProcessedAt = now;
        notification.Outcome = Limit(outcome, 60);
        notification.LastError = null;
        await database.SaveChangesAsync(cancellationToken);
        database.ChangeTracker.Clear();
    }

    public async Task RetryLaterAsync(Guid id, string error, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var notification = await database.Notifications.SingleAsync(n => n.Id == id, cancellationToken);
        notification.Attempts++;
        notification.LastError = Limit(error, 200);
        if (notification.Attempts >= 10) notification.QuarantinedAt = now;
        else notification.NextAttemptAt = now.AddSeconds(Math.Min(300, 2 * Math.Pow(2, notification.Attempts)));
        await database.SaveChangesAsync(cancellationToken);
        database.ChangeTracker.Clear();
    }

    private static string? Limit(string? value, int maximum) => value is null || value.Length <= maximum ? value : value[..maximum];
}
