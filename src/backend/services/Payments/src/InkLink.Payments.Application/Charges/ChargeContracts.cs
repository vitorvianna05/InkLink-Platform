using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Charges;

public sealed record ChargeInput(Guid EngagementId, Guid ProposalId, string? Method, string? CardToken);
public sealed record AmountView(decimal Total, decimal PlatformFee, decimal ArtistShare, string Currency);
public sealed record PixView(string CopyPaste, DateTimeOffset ExpiresAt);
public sealed record CardView(string? Brand, string LastFourDigits);
public sealed record ChargeView(Guid Id, Guid EngagementId, Guid ProposalId, string Method, string Status, AmountView Amount, int FeeBasisPoints,
    PixView? Pix, CardView? Card, string? FailureReason, DateTimeOffset CreatedAt, DateTimeOffset? PaidAt);
public sealed record CardTokenizationView(string Kind, string? PublicKey);
public sealed record PaymentsConfigurationView(decimal MinimumAmount, decimal MaximumAmount, string Currency, int FeeBasisPoints, CardTokenizationView CardTokenization);

/// <summary>Taxa vigente e limites da cobrança (decisão 0022, pontos de cálculo e 22).</summary>
public sealed record PaymentsSettings(int FeeBasisPoints, long MinimumCents, long MaximumCents)
{
    public static PaymentsSettings Validate(int feeBasisPoints, long minimumCents, long maximumCents)
    {
        if (feeBasisPoints is < 0 or > Split.FullBasisPoints || minimumCents < 1 || maximumCents > Money.MaximumCents || minimumCents > maximumCents)
            throw new InvalidOperationException("Payments fee and amount limits are invalid.");
        return new(feeBasisPoints, minimumCents, maximumCents);
    }
}

/// <summary>Resposta da reserva da proposta em Engagements: o valor vem só de lá.</summary>
public sealed record PaymentHold(Guid EngagementId, Guid ProposalId, Guid ClientId, Guid ArtistAccountId, decimal Amount, string Currency, long Revision);

public interface IEngagementsDirectory
{
    /// <summary>Reserva a proposta vigente para a cobrança. Falhas chegam como <see cref="PaymentsFailure"/> já traduzidas.</summary>
    Task<PaymentHold> HoldAsync(Guid engagementId, Guid proposalId, Guid chargeId, Guid clientId, CancellationToken cancellationToken);
    Task ReleaseAsync(Guid engagementId, Guid proposalId, Guid chargeId, CancellationToken cancellationToken);
}

/// <summary>Evento de integração gravado na Outbox na mesma transação da mudança de estado.</summary>
public sealed record PaymentEvent(Guid ChargeId, string Type, string RoutingKey, DateTimeOffset OccurredAt, object Data);
public sealed record ChargeMutation<T>(T Result, IReadOnlyList<PaymentEvent> Events);
public sealed record ChargeOutcome(Charge Charge, ChargeChange Change);

public interface IChargeStore
{
    Task<Charge?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<Charge?> FindByRequestAsync(Guid clientId, Guid key, CancellationToken cancellationToken);
    Task<Charge?> FindActiveForProposalAsync(Guid proposalId, CancellationToken cancellationToken);
    Task<Charge?> FindByProviderAsync(string provider, string? externalId, string? code, CancellationToken cancellationToken);
    Task<Page<Charge>> ListAsync(Guid engagementId, Guid participant, int limit, Guid? before, CancellationToken cancellationToken);
    /// <summary>Grava em processing. Conflito de chave do cliente devolve a cobrança existente com Created = false.</summary>
    Task<Creation<Charge>> AddAsync(Charge charge, CancellationToken cancellationToken);
    /// <summary>Bloqueia a cobrança, aplica a mudança e grava os eventos na Outbox, tudo na mesma transação.</summary>
    Task<T> ChangeAsync<T>(Guid id, Func<Charge, ChargeMutation<T>> change, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ReconciliationCandidatesAsync(DateTimeOffset processingBefore, DateTimeOffset pendingUnchangedBefore, DateTimeOffset expiredBefore, int limit,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> LateRefundsAsync(int limit, CancellationToken cancellationToken);
}

public static class ChargeText
{
    public static string Method(PaymentMethod method) => method == PaymentMethod.Pix ? "pix" : "card";
    public static string Status(ChargeStatus status) => status.ToString().ToLowerInvariant();
    public static string? Failure(FailureReason? reason) => reason switch
    {
        FailureReason.CardDeclined => "cardDeclined",
        FailureReason.InsufficientFunds => "insufficientFunds",
        FailureReason.AuthenticationFailed => "authenticationFailed",
        FailureReason.Expired => "expired",
        FailureReason.Canceled => "canceled",
        FailureReason.ProviderError => "providerError",
        _ => null
    };

    public static AmountView Amount(Charge charge) => new(Money.FromCents(charge.TotalCents), Money.FromCents(charge.PlatformFeeCents),
        Money.FromCents(charge.ArtistShareCents), "BRL");

    /// <summary>O artista vê valores e situação, sem dados de Pix ou cartão do cliente.</summary>
    public static ChargeView View(Charge charge, bool asClient) => new(charge.Id, charge.EngagementId, charge.ProposalId, Method(charge.Method), Status(charge.Status),
        Amount(charge), charge.FeeBasisPoints,
        asClient && charge.PixCopyPaste is not null && charge.Status == ChargeStatus.Pending ? new PixView(charge.PixCopyPaste, charge.PixExpiresAt ?? charge.ExpiresAt) : null,
        asClient && charge.CardLastFour is not null ? new CardView(charge.CardBrand, charge.CardLastFour) : null,
        Failure(charge.FailureReason), charge.CreatedAt, charge.PaidAt);
}

/// <summary>Eventos da P15: sem nomes, dados de cartão, Pix, documentos ou dados bancários.</summary>
public static class PaymentEvents
{
    public const string PaidType = "payments.charge-paid.v1";
    public const string FailedType = "payments.charge-failed.v1";

    public static PaymentEvent Paid(Charge charge) => new(charge.Id, PaidType, "payment.charge-paid", charge.PaidAt ?? charge.UpdatedAt, new
    {
        chargeId = charge.Id,
        engagementId = charge.EngagementId,
        proposalId = charge.ProposalId,
        clientId = charge.ClientId,
        artistAccountId = charge.ArtistAccountId,
        method = ChargeText.Method(charge.Method),
        amount = ChargeText.Amount(charge),
        feeBasisPoints = charge.FeeBasisPoints,
        paidAt = charge.PaidAt
    });

    public static PaymentEvent Failed(Charge charge) => new(charge.Id, FailedType, "payment.charge-failed", charge.FinishedAt ?? charge.UpdatedAt, new
    {
        chargeId = charge.Id,
        engagementId = charge.EngagementId,
        proposalId = charge.ProposalId,
        status = ChargeText.Status(charge.Status),
        failedAt = charge.FinishedAt ?? charge.UpdatedAt
    });
}
