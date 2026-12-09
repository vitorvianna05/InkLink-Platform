using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Infrastructure.Providers.Simulated;

/// <summary>
/// Provedor simulado para Development e Testing, como o simulador de SMS da decisão 0020. Guarda o estado em memória:
/// reiniciar o serviço apaga as cobranças simuladas, e a reconciliação as encerra. Regras em contracts/p15-payments.md.
/// </summary>
public sealed partial class SimulatedProvider : IPaymentProvider, IPaymentRecipientGateway, IPaymentChargeGateway, IPaymentNotificationTranslator
{
    public const string ProviderName = "Simulated";
    public const string SignatureHeader = "X-InkLink-Simulator-Signature";
    public const string PendingVerificationAccount = "0000001";
    public static readonly TimeSpan VerificationDelay = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<string, SimulatedCharge> charges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> pendingRecipients = new(StringComparer.Ordinal);
    private readonly byte[] secret = RandomNumberGenerator.GetBytes(32);
    private readonly TimeProvider clock;
    private readonly Lock gate = new();

    public SimulatedProvider(TimeProvider clock) => this.clock = clock;

    public string Name => ProviderName;
    public string RouteName => "simulated";
    public IPaymentRecipientGateway Recipients => this;
    public IPaymentChargeGateway Charges => this;
    public IPaymentNotificationTranslator Notifications => this;
    public CardTokenization Tokenization { get; } = new("simulated", null);

    public Task<ProviderRecipient> CreateAsync(RecipientRegistration registration, CancellationToken cancellationToken)
    {
        var id = "sim_rp_" + Guid.NewGuid().ToString("N");
        if (registration.Profile.BankAccount.Account != PendingVerificationAccount) return Task.FromResult(new ProviderRecipient(id, RecipientStatus.Active));
        pendingRecipients[id] = clock.GetUtcNow();
        var link = Link(id);
        return Task.FromResult(new ProviderRecipient(id, RecipientStatus.Pending, link.Url, link.ExpiresAt));
    }

    // Recebedor pendente é aprovado 30 segundos depois do cadastro; desconhecido (após reinício) conta como ativo.
    public Task<ProviderRecipient> GetAsync(string externalId, CancellationToken cancellationToken) =>
        Task.FromResult(new ProviderRecipient(externalId, pendingRecipients.TryGetValue(externalId, out var created) && created + VerificationDelay > clock.GetUtcNow()
            ? RecipientStatus.Pending : RecipientStatus.Active));

    public Task<VerificationLink> CreateVerificationLinkAsync(string externalId, CancellationToken cancellationToken) => Task.FromResult(Link(externalId));

    public Task<ChargeObservation> CreateAsync(ChargeRequest request, CancellationToken cancellationToken)
    {
        if (request.Split.PlatformFeeCents + request.Split.ArtistShareCents != request.Split.TotalCents || !request.RecipientExternalId.StartsWith("sim_rp_", StringComparison.Ordinal))
            throw new ProviderRejectedException("Invalid split or recipient.");
        lock (gate)
        {
            if (charges.Values.Any(charge => charge.Code == request.Code)) throw new ProviderRejectedException("Duplicate code.");
            var id = "sim_ch_" + Guid.NewGuid().ToString("N");
            var now = clock.GetUtcNow();
            SimulatedCharge charge;
            if (request.Method == PaymentMethod.Pix)
            {
                charge = new(id, request.Code, request.Method, new ChargeObservation(ChargeStatus.Pending, ExternalId: id,
                    PixCopyPaste: "00020126580014br.gov.bcb.pix0136" + Guid.NewGuid() + "5204000053039865406" + (request.Split.TotalCents / 100m).ToString("0.00",
                        System.Globalization.CultureInfo.InvariantCulture) + "5802BR5917InkLink Simulado6009Sao Paulo62070503***6304SIMU",
                    PixExpiresAt: request.ExpiresAt));
            }
            else
            {
                var token = TokenPattern().Match(request.CardToken ?? string.Empty);
                if (!token.Success) throw new ProviderRejectedException("Invalid card token.", FailureReason.AuthenticationFailed);
                var (brand, last) = (token.Groups["brand"].Value, token.Groups["last"].Value);
                var observation = last switch
                {
                    "0002" => new ChargeObservation(ChargeStatus.Refused, FailureReason.CardDeclined),
                    "0051" => new ChargeObservation(ChargeStatus.Refused, FailureReason.InsufficientFunds),
                    "3220" => new ChargeObservation(ChargeStatus.Pending),
                    _ => new ChargeObservation(ChargeStatus.Paid, PaidAt: now)
                };
                charge = new(id, request.Code, request.Method, observation with { ExternalId = id, CardBrand = brand, CardLastFour = last });
            }
            charges[id] = charge;
            return Task.FromResult(charge.State);
        }
    }

    public Task<ChargeObservation?> FindAsync(string? externalId, string code, CancellationToken cancellationToken)
    {
        var charge = externalId is not null && charges.TryGetValue(externalId, out var found) ? found : charges.Values.FirstOrDefault(c => c.Code == code);
        return Task.FromResult(charge?.State);
    }

    public Task<ChargeObservation> CancelAsync(string externalId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!charges.TryGetValue(externalId, out var charge)) throw new ProviderRejectedException("Unknown charge.");
            if (charge.State.Status == ChargeStatus.Pending) charge.State = charge.State with { Status = ChargeStatus.Canceled, Failure = FailureReason.Canceled };
            return Task.FromResult(charge.State);
        }
    }

    public Task RefundAsync(string externalId, long amountCents, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (!charges.TryGetValue(externalId, out var charge)) throw new ProviderRejectedException("Unknown charge.");
            charge.State = charge.State with { Status = ChargeStatus.Refunded };
            return Task.CompletedTask;
        }
    }

    /// <summary>Simula o resultado do banco e devolve a notificação assinada que percorre a rota normal (Inbox e reconsulta).</summary>
    public NotificationRequest Settle(string externalId, ChargeStatus outcome)
    {
        lock (gate)
        {
            if (!charges.TryGetValue(externalId, out var charge)) throw new ProviderRejectedException("Unknown charge.");
            if (charge.State.Status == ChargeStatus.Pending)
                charge.State = outcome == ChargeStatus.Paid
                    ? charge.State with { Status = ChargeStatus.Paid, PaidAt = clock.GetUtcNow() }
                    : charge.State with { Status = ChargeStatus.Expired, Failure = FailureReason.Expired };
            var body = JsonSerializer.Serialize(new SimulatedNotice("sim_evt_" + Guid.NewGuid().ToString("N"), externalId));
            return new NotificationRequest(new Dictionary<string, string> { [SignatureHeader] = Sign(body) }, body);
        }
    }

    public NotificationHint Translate(NotificationRequest request)
    {
        if (!request.Headers.TryGetValue(SignatureHeader, out var signature)
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(Sign(request.Body))))
            throw new NotificationRejectedException("Invalid simulator signature.");
        var notice = JsonSerializer.Deserialize<SimulatedNotice>(request.Body) ?? throw new NotificationRejectedException("Empty notice.");
        return new NotificationHint(notice.EventId, NotificationKind.Charge, ChargeExternalId: notice.ChargeId);
    }

    private VerificationLink Link(string id) =>
        new(new Uri("https://verificacao.simulador.invalid/" + Uri.EscapeDataString(id)), clock.GetUtcNow().AddMinutes(20));

    private string Sign(string body) => Convert.ToHexString(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(body)));

    [GeneratedRegex("^sim_(?<brand>visa|mastercard|elo|amex)_(?<last>[0-9]{4})$", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    private sealed class SimulatedCharge(string id, string code, PaymentMethod method, ChargeObservation state)
    {
        public string Id { get; } = id;
        public string Code { get; } = code;
        public PaymentMethod Method { get; } = method;
        public ChargeObservation State { get; set; } = state;
    }

    private sealed record SimulatedNotice(string EventId, string ChargeId);
}
