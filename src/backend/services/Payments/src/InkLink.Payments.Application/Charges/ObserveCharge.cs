using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Charges;

/// <summary>
/// Caso de uso único e idempotente que aplica um resultado consultado no provedor: usado na criação, nas notificações,
/// no cancelamento e na reconciliação, com o mesmo controle de transições e a mesma Outbox.
/// </summary>
public sealed class ObserveCharge(IChargeStore charges, TimeProvider clock)
{
    public Task<ChargeOutcome> ApplyAsync(Guid chargeId, ChargeObservation observation, CancellationToken cancellationToken) =>
        charges.ChangeAsync(chargeId, charge =>
        {
            var change = charge.Observe(observation, clock.GetUtcNow());
            IReadOnlyList<PaymentEvent> events = change switch
            {
                ChargeChange.Paid => [PaymentEvents.Paid(charge)],
                ChargeChange.Failed => [PaymentEvents.Failed(charge)],
                _ => []
            };
            return new ChargeMutation<ChargeOutcome>(new ChargeOutcome(charge, change), events);
        }, cancellationToken);
}
