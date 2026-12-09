namespace InkLink.Payments.Domain;

public enum RecipientStatus { Pending, InReview, Active, Refused, Suspended }
public enum DocumentType { Cpf, Cnpj }

/// <summary>
/// Conta de recebimento do artista no provedor. Guarda só a referência externa, a situação e dados mascarados;
/// documento e conta bancária completos vão ao provedor e não são persistidos (decisão 0022).
/// </summary>
public sealed class Recipient
{
    private Recipient() { }
    public Guid Id { get; private set; }
    public Guid ArtistAccountId { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    public string ExternalId { get; private set; } = string.Empty;
    public RecipientStatus Status { get; private set; }
    public DocumentType DocumentType { get; private set; }
    public string BankCode { get; private set; } = string.Empty;
    public string BankAccountLastFour { get; private set; } = string.Empty;
    public Guid RequestKey { get; private set; }
    public string RequestFingerprint { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset CheckedAt { get; private set; }

    public bool CanReceive => Status == RecipientStatus.Active;
    public bool AwaitsVerification => Status is RecipientStatus.Pending or RecipientStatus.InReview;

    public static Recipient Create(Guid artistAccountId, string provider, string externalId, RecipientStatus status, DocumentType documentType,
        string bankCode, string accountNumber, Guid requestKey, string fingerprint, DateTimeOffset now)
    {
        if (artistAccountId == Guid.Empty) throw new InvalidPaymentData("artistAccountId", "A nonempty UUID is required.");
        if (requestKey == Guid.Empty) throw new InvalidPaymentData("idempotencyKey", "A nonempty UUID is required.");
        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(externalId) || externalId.Length > 120)
            throw new InvalidPaymentData("provider", "Provider reference is required.");
        var digits = new string(accountNumber.Where(char.IsAsciiDigit).ToArray());
        var instant = Money.Instant(now);
        return new Recipient
        {
            Id = Guid.CreateVersion7(),
            ArtistAccountId = artistAccountId,
            Provider = provider,
            ExternalId = externalId,
            Status = status,
            DocumentType = documentType,
            BankCode = bankCode,
            BankAccountLastFour = digits.Length <= 4 ? digits : digits[^4..],
            RequestKey = requestKey,
            RequestFingerprint = fingerprint,
            CreatedAt = instant,
            UpdatedAt = instant,
            CheckedAt = instant
        };
    }

    public bool Observe(RecipientStatus status, DateTimeOffset now)
    {
        CheckedAt = Money.Instant(now);
        if (status == Status) return false;
        Status = status;
        UpdatedAt = CheckedAt;
        return true;
    }
}
