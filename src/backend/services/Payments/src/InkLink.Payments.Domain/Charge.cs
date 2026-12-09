namespace InkLink.Payments.Domain;

public enum PaymentMethod { Pix, Card }

/// <summary>Estados internos da cobrança (contratos da P15). Nenhum estado do provedor aparece aqui.</summary>
public enum ChargeStatus { Processing, Pending, Paid, Refused, Expired, Canceled, Failed, Refunded, Disputed }

public enum FailureReason { CardDeclined, InsufficientFunds, AuthenticationFailed, Expired, Canceled, ProviderError }

/// <summary>Pagamento confirmado depois de a cobrança terminar como falha: reembolso integral obrigatório.</summary>
public enum LateRefund { None, Required, Completed }

/// <summary>Resultado consultado no provedor, já traduzido pelo adaptador para os termos da InkLink.</summary>
public sealed record ChargeObservation(ChargeStatus Status, FailureReason? Failure = null, DateTimeOffset? PaidAt = null, string? ExternalId = null,
    string? PixCopyPaste = null, DateTimeOffset? PixExpiresAt = null, string? CardBrand = null, string? CardLastFour = null);

public enum ChargeChange { None, Updated, Paid, Failed, LatePayment, Ignored }

public sealed class Charge
{
    public static readonly TimeSpan PixValidity = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan CardAuthenticationValidity = TimeSpan.FromMinutes(15);

    private static readonly Dictionary<ChargeStatus, ChargeStatus[]> Transitions = new()
    {
        [ChargeStatus.Processing] = [ChargeStatus.Pending, ChargeStatus.Paid, ChargeStatus.Refused, ChargeStatus.Failed],
        [ChargeStatus.Pending] = [ChargeStatus.Paid, ChargeStatus.Refused, ChargeStatus.Expired, ChargeStatus.Canceled],
        [ChargeStatus.Paid] = [ChargeStatus.Refunded, ChargeStatus.Disputed]
    };

    private Charge() { }
    public Guid Id { get; private set; }
    public Guid EngagementId { get; private set; }
    public Guid ProposalId { get; private set; }
    public Guid ClientId { get; private set; }
    public Guid ArtistAccountId { get; private set; }
    public Guid RecipientId { get; private set; }
    public PaymentMethod Method { get; private set; }
    public ChargeStatus Status { get; private set; }
    public long TotalCents { get; private set; }
    public long PlatformFeeCents { get; private set; }
    public long ArtistShareCents { get; private set; }
    public int FeeBasisPoints { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string Code { get; private set; } = string.Empty;
    public string? ExternalId { get; private set; }
    public string? PixCopyPaste { get; private set; }
    public DateTimeOffset? PixExpiresAt { get; private set; }
    public string? CardBrand { get; private set; }
    public string? CardLastFour { get; private set; }
    public FailureReason? FailureReason { get; private set; }
    public Guid RequestKey { get; private set; }
    public string RequestFingerprint { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public LateRefund LateRefund { get; private set; }
    public string? Diagnostic { get; private set; }

    public bool IsActive => Status is ChargeStatus.Processing or ChargeStatus.Pending;
    public bool IsFailure => Status is ChargeStatus.Refused or ChargeStatus.Expired or ChargeStatus.Canceled or ChargeStatus.Failed;
    public Split Split => new(TotalCents, PlatformFeeCents, ArtistShareCents, FeeBasisPoints);

    /// <summary>Grava a cobrança em processing, com código próprio, antes de qualquer chamada ao provedor.</summary>
    public static Charge Open(Guid id, Guid engagementId, Guid proposalId, Guid clientId, Guid artistAccountId, Guid recipientId, PaymentMethod method,
        Split split, string provider, Guid requestKey, string fingerprint, DateTimeOffset now)
    {
        foreach (var (value, field) in new[] { (id, "chargeId"), (engagementId, "engagementId"), (proposalId, "proposalId"), (clientId, "clientId"),
            (artistAccountId, "artistAccountId"), (recipientId, "recipientId"), (requestKey, "idempotencyKey") })
            if (value == Guid.Empty) throw new InvalidPaymentData(field, "A nonempty UUID is required.");
        if (clientId == artistAccountId) throw new InvalidPaymentData("clientId", "The artist cannot pay their own proposal.");
        if (split.PlatformFeeCents + split.ArtistShareCents != split.TotalCents) throw new InvalidPaymentData("amount", "Split must add up to the total.");
        if (string.IsNullOrWhiteSpace(provider)) throw new InvalidPaymentData("provider", "Provider is required.");
        var instant = Money.Instant(now);
        return new Charge
        {
            Id = id,
            EngagementId = engagementId,
            ProposalId = proposalId,
            ClientId = clientId,
            ArtistAccountId = artistAccountId,
            RecipientId = recipientId,
            Method = method,
            Status = ChargeStatus.Processing,
            TotalCents = split.TotalCents,
            PlatformFeeCents = split.PlatformFeeCents,
            ArtistShareCents = split.ArtistShareCents,
            FeeBasisPoints = split.FeeBasisPoints,
            Provider = provider,
            Code = "inklink_" + id.ToString("N"),
            RequestKey = requestKey,
            RequestFingerprint = fingerprint,
            CreatedAt = instant,
            UpdatedAt = instant,
            ExpiresAt = instant + (method == PaymentMethod.Pix ? PixValidity : CardAuthenticationValidity)
        };
    }

    public static bool CanMove(ChargeStatus from, ChargeStatus to) => Transitions.TryGetValue(from, out var next) && next.Contains(to);

    /// <summary>
    /// Aplica um resultado consultado no provedor. Uma transição nunca volta a um estado anterior; resultados fora de ordem
    /// são ignorados e registrados. Pagamento confirmado para cobrança encerrada como falha mantém o estado e exige reembolso.
    /// </summary>
    public ChargeChange Observe(ChargeObservation observed, DateTimeOffset now)
    {
        var details = Details(observed);
        if (observed.Status == Status)
        {
            if (details) UpdatedAt = Money.Instant(now);
            return details ? ChargeChange.Updated : ChargeChange.None;
        }
        if (observed.Status == ChargeStatus.Paid && IsFailure)
        {
            if (LateRefund != LateRefund.None) return ChargeChange.None;
            LateRefund = LateRefund.Required;
            Diagnostic = "late_payment_after_" + Status.ToString().ToLowerInvariant();
            UpdatedAt = Money.Instant(now);
            return ChargeChange.LatePayment;
        }
        if (!CanMove(Status, observed.Status))
        {
            Diagnostic = $"ignored_{observed.Status.ToString().ToLowerInvariant()}_after_{Status.ToString().ToLowerInvariant()}";
            return ChargeChange.Ignored;
        }
        Status = observed.Status;
        UpdatedAt = Money.Instant(now);
        switch (Status)
        {
            case ChargeStatus.Paid:
                PaidAt = Money.Instant(observed.PaidAt ?? now);
                FinishedAt = UpdatedAt;
                return ChargeChange.Paid;
            case ChargeStatus.Refused or ChargeStatus.Expired or ChargeStatus.Canceled or ChargeStatus.Failed:
                FailureReason = observed.Failure ?? Status switch
                {
                    ChargeStatus.Refused => Domain.FailureReason.CardDeclined,
                    ChargeStatus.Expired => Domain.FailureReason.Expired,
                    ChargeStatus.Canceled => Domain.FailureReason.Canceled,
                    _ => Domain.FailureReason.ProviderError
                };
                FinishedAt = UpdatedAt;
                return ChargeChange.Failed;
            default:
                return ChargeChange.Updated;
        }
    }

    public bool ExpiredAt(DateTimeOffset now, TimeSpan grace) => Status == ChargeStatus.Pending && ExpiresAt + grace < now;

    public void RefundCompleted(DateTimeOffset now)
    {
        if (LateRefund != LateRefund.Required) return;
        LateRefund = LateRefund.Completed;
        UpdatedAt = Money.Instant(now);
    }

    private bool Details(ChargeObservation observed)
    {
        var changed = false;
        if (observed.ExternalId is { Length: > 0 } external && ExternalId is null) { ExternalId = Limit(external, 120); changed = true; }
        if (Method == PaymentMethod.Pix && observed.PixCopyPaste is { Length: > 0 } code && PixCopyPaste is null)
        {
            PixCopyPaste = Limit(code, 1000);
            PixExpiresAt = observed.PixExpiresAt is { } expires ? Money.Instant(expires) : ExpiresAt;
            changed = true;
        }
        if (Method == PaymentMethod.Card && observed.CardLastFour is { Length: 4 } last && CardLastFour is null && last.All(char.IsAsciiDigit))
        {
            CardLastFour = last;
            CardBrand = observed.CardBrand is { Length: > 0 } brand ? Limit(brand.ToLowerInvariant(), 20) : null;
            changed = true;
        }
        return changed;
    }

    private static string Limit(string value, int maximum) => value.Length <= maximum ? value : value[..maximum];
}
