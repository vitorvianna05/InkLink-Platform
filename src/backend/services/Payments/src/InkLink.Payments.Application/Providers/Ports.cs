using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Application.Providers;

// Portas neutras da decisão 0022: Domain e Application não conhecem nomes, estados ou erros de nenhum provedor.
// Cada adaptador (Simulated, PagarMe e, no futuro, Stripe) traduz os termos do provedor para estes tipos.

public sealed record Address(string Street, string Number, string? Complement, string Neighborhood, string City, string State, string ZipCode);
public sealed record Person(string Name, string Document, string Email, string Phone, DateOnly Birthdate, long MonthlyIncomeCents, string Occupation);
public sealed record BankAccount(string HolderName, string Bank, string Branch, string? BranchDigit, string Account, string AccountDigit, bool Savings);

/// <summary>Dados cadastrais normalizados e validados; repassados ao provedor e nunca persistidos pela InkLink.</summary>
public sealed record RecipientProfile(DocumentType DocumentType, string Document, string Name, string? TradingName, string Email, string Phone,
    DateOnly? Birthdate, long? MonthlyIncomeCents, long? AnnualRevenueCents, string? Occupation, Address Address, Person? Representative, BankAccount BankAccount);

public sealed record RecipientRegistration(Guid ArtistAccountId, string Code, RecipientProfile Profile);
public sealed record ProviderRecipient(string ExternalId, RecipientStatus Status, Uri? VerificationUrl = null, DateTimeOffset? VerificationExpiresAt = null);
public sealed record VerificationLink(Uri Url, DateTimeOffset ExpiresAt);

public sealed record ChargeRequest(string Code, PaymentMethod Method, Split Split, string? CardToken, string RecipientExternalId, Guid ClientId, Payer Payer,
    DateTimeOffset ExpiresAt, string Description);

/// <summary>Aviso de notificação já autenticado. Só indica o que reconsultar; nenhum estado é aplicado a partir dele.</summary>
public enum NotificationKind { Charge, Recipient, Unknown }
public sealed record NotificationHint(string EventId, NotificationKind Kind, string? ChargeExternalId = null, string? ChargeCode = null, string? RecipientExternalId = null);
public sealed record NotificationRequest(IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>Falha antes do envio: o provedor certamente não registrou nada.</summary>
public sealed class ProviderUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
/// <summary>Recusa definitiva do provedor (dados rejeitados, recebedor bloqueado): nada foi cobrado.</summary>
public sealed class ProviderRejectedException(string message, FailureReason reason = FailureReason.ProviderError) : Exception(message)
{
    public FailureReason Reason { get; } = reason;
}
/// <summary>Tempo esgotado ou conexão interrompida depois do envio: o resultado só é conhecido por reconsulta.</summary>
public sealed class ProviderOutcomeUnknownException(string message, Exception? inner = null) : Exception(message, inner);
/// <summary>Notificação sem autenticidade comprovada: nada é gravado.</summary>
public sealed class NotificationRejectedException(string message) : Exception(message);

public interface IPaymentRecipientGateway
{
    Task<ProviderRecipient> CreateAsync(RecipientRegistration registration, CancellationToken cancellationToken);
    Task<ProviderRecipient> GetAsync(string externalId, CancellationToken cancellationToken);
    Task<VerificationLink> CreateVerificationLinkAsync(string externalId, CancellationToken cancellationToken);
}

public interface IPaymentChargeGateway
{
    /// <summary>Cria a cobrança com a divisão em valores absolutos calculados pela InkLink.</summary>
    Task<ChargeObservation> CreateAsync(ChargeRequest request, CancellationToken cancellationToken);
    /// <summary>Consulta pelo identificador externo ou, sem ele, pelo código próprio. Null quando o provedor não tem registro.</summary>
    Task<ChargeObservation?> FindAsync(string? externalId, string code, CancellationToken cancellationToken);
    Task<ChargeObservation> CancelAsync(string externalId, CancellationToken cancellationToken);
    Task RefundAsync(string externalId, long amountCents, CancellationToken cancellationToken);
}

public interface IPaymentNotificationTranslator
{
    NotificationHint Translate(NotificationRequest request);
}

/// <summary>Adaptador de um provedor. Vários coexistem: cobranças antigas continuam no adaptador de origem.</summary>
public interface IPaymentProvider
{
    string Name { get; }
    /// <summary>Segmento da rota de notificações, em minúsculas (por exemplo, pagarme).</summary>
    string RouteName { get; }
    IPaymentRecipientGateway Recipients { get; }
    IPaymentChargeGateway Charges { get; }
    IPaymentNotificationTranslator Notifications { get; }
    CardTokenization Tokenization { get; }
}

public sealed record CardTokenization(string Kind, string? PublicKey);

public interface IPaymentProviders
{
    IPaymentProvider Current { get; }
    IPaymentProvider Get(string name);
    IPaymentProvider? FindByRoute(string routeName);
}
