using InkLink.Engagements.Application.Payments;
using Microsoft.Extensions.DependencyInjection;

namespace InkLink.Engagements.IntegrationTests;

/// <summary>
/// Aceite pelo caminho do Payments (P15) para as suítes que precisam de um atendimento Agreed: reserva a proposta
/// e aplica payments.charge-paid.v1 pelos mesmos casos de uso da rota técnica e do consumidor, sem broker.
/// </summary>
public static class PaymentAcceptance
{
    public static async Task<Guid> AcceptAsync(IServiceProvider services, Guid engagementId, Guid proposalId, Guid clientId, DateTimeOffset? paidAt = null)
    {
        var charge = Guid.CreateVersion7();
        using var scope = services.CreateScope();
        var hold = await scope.ServiceProvider.GetRequiredService<ManagePaymentHold>().HoldAsync(engagementId, proposalId, new PaymentHoldInput(charge, clientId), default);
        await scope.ServiceProvider.GetRequiredService<RecordPayment>().ExecuteAsync(Paid(charge, hold, paidAt ?? DateTimeOffset.UtcNow), default);
        return charge;
    }

    public static PaymentEnvelope Paid(Guid charge, PaymentHoldView hold, DateTimeOffset paidAt)
    {
        var fee = Math.Round(hold.Amount * 0.1m, 2, MidpointRounding.AwayFromZero);
        return new(Guid.CreateVersion7(), RecordPayment.PaidType, 1, paidAt, Guid.NewGuid().ToString("N"), null,
            new PaymentEventData(charge, hold.EngagementId, hold.ProposalId, hold.ClientId, hold.ArtistAccountId, "pix",
                new PaymentAmount(hold.Amount, fee, hold.Amount - fee, "BRL"), 1000, paidAt, null, null));
    }

    public static PaymentEnvelope Failed(Guid charge, Guid engagementId, Guid proposalId, string status = "expired") =>
        new(Guid.CreateVersion7(), RecordPayment.FailedType, 1, DateTimeOffset.UtcNow, Guid.NewGuid().ToString("N"), null,
            new PaymentEventData(charge, engagementId, proposalId, null, null, null, null, null, null, status, DateTimeOffset.UtcNow));
}
