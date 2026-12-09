using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Application.Recipients;

namespace InkLink.Payments.Application.Notifications;

public sealed record ReceivedNotification(Guid Id, string Provider, string EventId, NotificationKind Kind, string? ChargeExternalId, string? ChargeCode,
    string? RecipientExternalId);

/// <summary>Inbox idempotente das notificações: o identificador do evento do provedor é gravado uma única vez.</summary>
public interface INotificationInbox
{
    /// <summary>Retorna false quando o evento já foi recebido.</summary>
    Task<bool> ReceiveAsync(string provider, NotificationHint hint, DateTimeOffset now, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReceivedNotification>> PendingAsync(DateTimeOffset now, int limit, CancellationToken cancellationToken);
    Task CompleteAsync(Guid id, string outcome, DateTimeOffset now, CancellationToken cancellationToken);
    Task RetryLaterAsync(Guid id, string error, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Etapas 1 e 2 da rota de notificações: autenticidade e Inbox. Nenhum estado é aplicado a partir do corpo.</summary>
public sealed class ReceiveNotification(IPaymentProviders providers, INotificationInbox inbox, TimeProvider clock)
{
    public async Task<bool> ExecuteAsync(string routeName, NotificationRequest request, CancellationToken cancellationToken)
    {
        var provider = providers.FindByRoute(routeName) ?? throw PaymentsFailure.NotFound();
        NotificationHint hint;
        try { hint = provider.Notifications.Translate(request); }
        catch (NotificationRejectedException) { throw new PaymentsFailure(PaymentsError.Unauthenticated, "payments.notification_rejected"); }
        if (string.IsNullOrWhiteSpace(hint.EventId) || hint.EventId.Length > 120) throw PaymentsFailure.Invalid("event", "Event identifier is required.");
        return await inbox.ReceiveAsync(provider.Name, hint, clock.GetUtcNow(), cancellationToken);
    }
}

/// <summary>Etapa 3, fora da requisição: reconsulta o provedor e aplica o estado consultado, não o recebido.</summary>
public sealed class ProcessNotifications(INotificationInbox inbox, IChargeStore charges, IRecipientStore recipients, IPaymentProviders providers,
    ObserveCharge observe, ManageRecipient manageRecipient, TimeProvider clock)
{
    public async Task<int> RunAsync(int limit, CancellationToken cancellationToken)
    {
        var pending = await inbox.PendingAsync(clock.GetUtcNow(), limit, cancellationToken);
        foreach (var notification in pending)
        {
            try
            {
                var outcome = await ProcessAsync(notification, cancellationToken);
                await inbox.CompleteAsync(notification.Id, outcome, clock.GetUtcNow(), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                await inbox.RetryLaterAsync(notification.Id, exception.GetType().Name, clock.GetUtcNow(), cancellationToken);
            }
        }
        return pending.Count;
    }

    private async Task<string> ProcessAsync(ReceivedNotification notification, CancellationToken cancellationToken)
    {
        switch (notification.Kind)
        {
            case NotificationKind.Charge:
                var charge = await charges.FindByProviderAsync(notification.Provider, notification.ChargeExternalId, notification.ChargeCode, cancellationToken);
                if (charge is null) return "unknown_charge";
                var observed = await providers.Get(charge.Provider).Charges.FindAsync(charge.ExternalId ?? notification.ChargeExternalId, charge.Code, cancellationToken);
                if (observed is null) return "not_found_at_provider";
                var result = await observe.ApplyAsync(charge.Id, observed, cancellationToken);
                return "charge_" + result.Change.ToString().ToLowerInvariant();
            case NotificationKind.Recipient when notification.RecipientExternalId is not null:
                var recipient = await recipients.FindByExternalAsync(notification.Provider, notification.RecipientExternalId, cancellationToken);
                if (recipient is null) return "unknown_recipient";
                return await manageRecipient.RefreshAsync(recipient, cancellationToken) is null ? "recipient_unchanged" : "recipient_checked";
            default:
                return "ignored_unknown_type";
        }
    }
}
