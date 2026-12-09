using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Reconciliation;

public sealed record ReconciliationReport(int Checked, int Changed, int Refunded, int RecipientsChecked);

/// <summary>
/// Rotina periódica da decisão 0022: leva toda cobrança a um estado terminal, recupera notificações perdidas,
/// reembolsa pagamentos tardios e atualiza recebedores em verificação.
/// </summary>
public sealed class ReconcileCharges(IChargeStore charges, IRecipientStore recipients, IPaymentProviders providers, ObserveCharge observe,
    ManageRecipient manageRecipient, TimeProvider clock)
{
    public static readonly TimeSpan ProcessingGrace = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan MissingLimit = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ExpiryGrace = TimeSpan.FromMinutes(2);
    // Pendente sem mudança há esse tempo é reconsultado mesmo dentro da validade: recupera notificação de pagamento perdida.
    public static readonly TimeSpan PendingRecheck = TimeSpan.FromMinutes(3);

    public async Task<ReconciliationReport> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        int checkedCount = 0, changed = 0, refunded = 0;
        foreach (var id in await charges.ReconciliationCandidatesAsync(now - ProcessingGrace, now - PendingRecheck, now - ExpiryGrace, 50, cancellationToken))
        {
            var charge = await charges.FindAsync(id, cancellationToken);
            if (charge is null) continue;
            checkedCount++;
            try
            {
                if (await ReconcileAsync(charge, now, cancellationToken)) changed++;
            }
            catch (Exception exception) when (exception is ProviderUnavailableException or ProviderOutcomeUnknownException or ProviderRejectedException) { }
        }
        foreach (var id in await charges.LateRefundsAsync(20, cancellationToken))
        {
            var charge = await charges.FindAsync(id, cancellationToken);
            if (charge?.ExternalId is null || charge.LateRefund != LateRefund.Required) continue;
            try
            {
                await providers.Get(charge.Provider).Charges.RefundAsync(charge.ExternalId, charge.TotalCents, cancellationToken);
                await charges.ChangeAsync(charge.Id, locked =>
                {
                    locked.RefundCompleted(clock.GetUtcNow());
                    return new ChargeMutation<bool>(true, []);
                }, cancellationToken);
                refunded++;
            }
            catch (Exception exception) when (exception is ProviderUnavailableException or ProviderOutcomeUnknownException or ProviderRejectedException) { }
        }
        var recipientsChecked = 0;
        foreach (var recipient in await recipients.AwaitingVerificationAsync(now - TimeSpan.FromMinutes(1), 50, cancellationToken))
        {
            await manageRecipient.RefreshAsync(recipient, cancellationToken);
            recipientsChecked++;
        }
        return new(checkedCount, changed, refunded, recipientsChecked);
    }

    private async Task<bool> ReconcileAsync(Charge charge, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var gateway = providers.Get(charge.Provider).Charges;
        var observed = await gateway.FindAsync(charge.ExternalId, charge.Code, cancellationToken);
        if (charge.Status == ChargeStatus.Processing)
        {
            if (observed is not null) return (await observe.ApplyAsync(charge.Id, observed, cancellationToken)).Change != ChargeChange.None;
            // Sem registro no provedor depois de 15 minutos: nada foi cobrado; a falha libera a proposta pelo evento.
            if (charge.CreatedAt + MissingLimit > now) return false;
            return (await observe.ApplyAsync(charge.Id, new ChargeObservation(ChargeStatus.Failed, FailureReason.ProviderError), cancellationToken)).Change
                != ChargeChange.None;
        }
        if (observed is not null && observed.Status != ChargeStatus.Pending)
            return (await observe.ApplyAsync(charge.Id, observed, cancellationToken)).Change != ChargeChange.None;
        if (!charge.ExpiredAt(now, ExpiryGrace)) return false;
        // Validade vencida e ainda pendente no provedor: cancela lá antes de encerrar como expirada.
        var final = charge.ExternalId is null || observed is null ? null : await gateway.CancelAsync(charge.ExternalId, cancellationToken);
        var result = final is { Status: ChargeStatus.Paid } ? final : new ChargeObservation(ChargeStatus.Expired, FailureReason.Expired);
        return (await observe.ApplyAsync(charge.Id, result, cancellationToken)).Change != ChargeChange.None;
    }
}
