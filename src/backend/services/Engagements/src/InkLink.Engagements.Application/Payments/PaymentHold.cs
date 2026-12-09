using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InkLink.Engagements.Application.Negotiations;
using InkLink.Engagements.Domain;

namespace InkLink.Engagements.Application.Payments;

public static class PaymentRules
{
    /// <summary>Mínimo da cobrança (decisão 0022, ponto 22). Propostas anteriores abaixo dele continuam válidas.</summary>
    public const decimal MinimumAmount = 100m;
}

public interface IPaymentsDirectory
{
    /// <summary>Consulta no Payments se o artista pode receber. Falha técnica: 503 engagements.payments_unavailable.</summary>
    Task<bool> CanReceiveAsync(Guid artistAccountId, CancellationToken cancellationToken);
}

public sealed record PaymentHoldInput(Guid ChargeId, Guid ClientId);
public sealed record PaymentHoldView(Guid EngagementId, Guid ProposalId, Guid ClientId, Guid ArtistAccountId, decimal Amount, string Currency, long Revision);

/// <summary>Reserva e liberação técnicas chamadas pelo Payments (contratos da P15).</summary>
public sealed class ManagePaymentHold(IEngagementStore store)
{
    public Task<PaymentHoldView> HoldAsync(Guid engagementId, Guid proposalId, PaymentHoldInput input, CancellationToken cancellationToken)
    {
        EngagementRules.Id(input.ChargeId, "chargeId");
        EngagementRules.Id(input.ClientId, "clientId");
        return store.ChangeAsync(engagementId, input.ClientId, false, null, proposalId, (engagement, proposals) =>
        {
            var proposal = proposals.SingleOrDefault(p => p.Id == proposalId) ?? throw ManageEngagements.NotFound();
            try { engagement.HoldForPayment(proposal, input.ChargeId); }
            catch (InvalidOperationException exception) { throw new EngagementsFailure(EngagementsError.Conflict, exception.Message); }
            return new EngagementChange<PaymentHoldView>(new(engagement.Id, proposal.Id, engagement.ClientId, engagement.ArtistAccountId, proposal.Amount, "BRL",
                engagement.Revision));
        }, cancellationToken);
    }

    public Task ReleaseAsync(Guid engagementId, Guid proposalId, Guid chargeId, CancellationToken cancellationToken)
    {
        EngagementRules.Id(chargeId, "chargeId");
        return store.ChangeForPaymentAsync(engagementId, proposalId, (engagement, proposal) => engagement.ReleasePayment(proposal, chargeId), cancellationToken);
    }
}

public sealed record PaymentAmount(decimal Total, decimal PlatformFee, decimal ArtistShare, string Currency);
public sealed record PaymentEventData(Guid ChargeId, Guid EngagementId, Guid ProposalId, Guid? ClientId, Guid? ArtistAccountId, string? Method,
    PaymentAmount? Amount, int? FeeBasisPoints, DateTimeOffset? PaidAt, string? Status, DateTimeOffset? FailedAt);
public sealed record PaymentEnvelope(Guid MessageId, string Type, int SchemaVersion, DateTimeOffset OccurredAt, string CorrelationId, string? CausationId,
    PaymentEventData Data, string? TraceParent = null);

public interface IPaymentReceiptStore
{
    /// <summary>Grava o evento na Inbox e aplica a mudança na mesma transação. Repetição com o mesmo conteúdo não aplica de novo.</summary>
    Task ApplyAsync(PaymentEnvelope envelope, string fingerprint, Action<Engagement, Proposal?> apply, CancellationToken cancellationToken);
}

/// <summary>Consome payments.charge-paid.v1 e payments.charge-failed.v1 (contratos da P15).</summary>
public sealed class RecordPayment(IPaymentReceiptStore store)
{
    public const string PaidType = "payments.charge-paid.v1";
    public const string FailedType = "payments.charge-failed.v1";

    public Task ExecuteAsync(PaymentEnvelope envelope, CancellationToken cancellationToken)
    {
        var data = envelope.Data;
        if (envelope.MessageId == Guid.Empty || envelope.Type is not (PaidType or FailedType) || envelope.SchemaVersion != 1 || envelope.OccurredAt == default
            || string.IsNullOrWhiteSpace(envelope.CorrelationId) || data is null || data.ChargeId == Guid.Empty || data.EngagementId == Guid.Empty
            || data.ProposalId == Guid.Empty)
            throw new InvalidEngagementData("event", "Unsupported payment event.");
        var paid = envelope.Type == PaidType;
        if (paid && (data.PaidAt is null || data.ClientId is null || data.ArtistAccountId is null || data.Amount is null))
            throw new InvalidEngagementData("event", "Incomplete payment event.");
        if (!paid && data.Status is not ("refused" or "expired" or "canceled" or "failed"))
            throw new InvalidEngagementData("event", "Unsupported failure status.");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope with { TraceParent = null }))));
        return store.ApplyAsync(envelope, fingerprint, (engagement, proposal) =>
        {
            if (!paid)
            {
                engagement.ReleasePayment(proposal, data.ChargeId);
                return;
            }
            // Payments só confirma cobranças que mantêm a reserva: divergência é erro de contrato enviado a diagnóstico.
            if (proposal is null || engagement.ClientId != data.ClientId || engagement.ArtistAccountId != data.ArtistAccountId || proposal.Amount != data.Amount!.Total)
                throw new InvalidEngagementData("event", "Payment does not match the held proposal.");
            try { engagement.CompletePayment(proposal, data.ChargeId, data.PaidAt!.Value); }
            catch (InvalidOperationException) { throw new InvalidEngagementData("event", "Payment does not match the held proposal."); }
        }, cancellationToken);
    }
}
