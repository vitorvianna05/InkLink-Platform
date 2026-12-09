using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Domain;

namespace InkLink.Payments.Infrastructure.Providers.PagarMe;

/// <summary>Configuração do adaptador. Chaves vêm de segredos e nunca são versionadas.</summary>
public sealed class PagarMeOptions
{
    public const string Section = "Payments:PagarMe";
    public Uri BaseAddress { get; set; } = new("https://api.pagar.me/core/v5/");
    public string SecretKey { get; set; } = string.Empty;
    public string PublicKey { get; set; } = string.Empty;
    /// <summary>Recebedor da InkLink: recebe a taxa e arca com as tarifas do provedor (decisão 0022).</summary>
    public string PlatformRecipientId { get; set; } = string.Empty;
    /// <summary>Credenciais HTTP Basic configuradas no webhook do painel. Sem elas, toda notificação é recusada.</summary>
    public string WebhookUser { get; set; } = string.Empty;
    public string WebhookPassword { get; set; } = string.Empty;
    public string StatementDescriptor { get; set; } = "INKLINK";

    public void Validate()
    {
        if (BaseAddress.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(SecretKey) || string.IsNullOrWhiteSpace(PublicKey)
            || !PlatformRecipientId.StartsWith("rp_", StringComparison.Ordinal) || WebhookUser.Length < 8 || WebhookPassword.Length < 24)
            throw new InvalidOperationException("Payments:PagarMe requires HTTPS, secret and public keys, the platform recipient and webhook credentials.");
    }
}

/// <summary>
/// Adaptador Pagar.me (API Core v5). Uma cobrança InkLink corresponde a um pedido fechado com uma única charge;
/// o identificador externo gravado é o da charge (ch_). Recebedores usam register_information e kyc_link.
/// Os mapeamentos de estado seguem a documentação pública e precisam ser confirmados no sandbox antes da produção (T15.06).
/// </summary>
public sealed class PagarMeProvider(HttpClient http, PagarMeOptions options, TimeProvider clock)
    : IPaymentProvider, IPaymentRecipientGateway, IPaymentChargeGateway, IPaymentNotificationTranslator
{
    public const string ProviderName = "PagarMe";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Name => ProviderName;
    public string RouteName => "pagarme";
    public IPaymentRecipientGateway Recipients => this;
    public IPaymentChargeGateway Charges => this;
    public IPaymentNotificationTranslator Notifications => this;
    public CardTokenization Tokenization => new("pagarme", options.PublicKey);

    public async Task<ProviderRecipient> CreateAsync(RecipientRegistration registration, CancellationToken cancellationToken)
    {
        var profile = registration.Profile;
        var company = profile.DocumentType == DocumentType.Cnpj;
        var register = company
            ? new JsonObject
            {
                ["type"] = "corporation",
                ["company_name"] = profile.Name,
                ["trading_name"] = profile.TradingName ?? profile.Name,
                ["email"] = profile.Email,
                ["document"] = profile.Document,
                ["annual_revenue"] = profile.AnnualRevenueCents,
                ["phone_numbers"] = Phones(profile.Phone),
                ["main_address"] = AddressJson(profile.Address),
                ["managing_partners"] = new JsonArray(PersonJson(profile.Representative!, profile.Address))
            }
            : new JsonObject
            {
                ["type"] = "individual",
                ["name"] = profile.Name,
                ["email"] = profile.Email,
                ["document"] = profile.Document,
                ["birthdate"] = profile.Birthdate!.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                ["monthly_income"] = profile.MonthlyIncomeCents,
                ["professional_occupation"] = profile.Occupation,
                ["phone_numbers"] = Phones(profile.Phone),
                ["address"] = AddressJson(profile.Address)
            };
        var bank = profile.BankAccount;
        var body = new JsonObject
        {
            ["code"] = registration.Code,
            ["register_information"] = register,
            ["default_bank_account"] = new JsonObject
            {
                ["holder_name"] = bank.HolderName,
                ["holder_type"] = company ? "company" : "individual",
                ["holder_document"] = profile.Document,
                ["bank"] = bank.Bank,
                ["branch_number"] = bank.Branch,
                ["branch_check_digit"] = bank.BranchDigit,
                ["account_number"] = bank.Account,
                ["account_check_digit"] = bank.AccountDigit,
                ["type"] = bank.Savings ? "savings" : "checking"
            },
            ["transfer_settings"] = new JsonObject { ["transfer_enabled"] = true, ["transfer_interval"] = "Daily", ["transfer_day"] = 0 },
            ["automatic_anticipation_settings"] = new JsonObject { ["enabled"] = false }
        };
        var created = await SendAsync(HttpMethod.Post, "recipients", body, registration.Code, creation: true, cancellationToken)
            ?? throw new ProviderOutcomeUnknownException("Empty recipient response.");
        var id = Text(created, "id") ?? throw new ProviderOutcomeUnknownException("Recipient without id.");
        return new ProviderRecipient(id, RecipientStatusOf(created));
    }

    public async Task<ProviderRecipient> GetAsync(string externalId, CancellationToken cancellationToken)
    {
        var recipient = await SendAsync(HttpMethod.Get, "recipients/" + Uri.EscapeDataString(externalId), null, null, creation: false, cancellationToken)
            ?? throw new ProviderRejectedException("Recipient not found.");
        return new ProviderRecipient(externalId, RecipientStatusOf(recipient));
    }

    public async Task<VerificationLink> CreateVerificationLinkAsync(string externalId, CancellationToken cancellationToken)
    {
        var link = await SendAsync(HttpMethod.Post, "recipients/" + Uri.EscapeDataString(externalId) + "/kyc_link", new JsonObject(), null, creation: false,
            cancellationToken) ?? throw new ProviderRejectedException("Verification link unavailable.");
        var url = Text(link, "url");
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new ProviderRejectedException("Verification link unavailable.");
        var expires = Date(link, "expire_at") ?? clock.GetUtcNow().AddMinutes(20);
        return new VerificationLink(uri, expires);
    }

    public async Task<ChargeObservation> CreateAsync(ChargeRequest request, CancellationToken cancellationToken)
    {
        var split = new JsonArray
        {
            new JsonObject
            {
                ["amount"] = request.Split.ArtistShareCents,
                ["recipient_id"] = request.RecipientExternalId,
                ["type"] = "flat",
                ["options"] = new JsonObject { ["charge_processing_fee"] = false, ["charge_remainder_fee"] = false, ["liable"] = false }
            },
            new JsonObject
            {
                ["amount"] = request.Split.PlatformFeeCents,
                ["recipient_id"] = options.PlatformRecipientId,
                ["type"] = "flat",
                ["options"] = new JsonObject { ["charge_processing_fee"] = true, ["charge_remainder_fee"] = true, ["liable"] = true }
            }
        };
        var payment = new JsonObject { ["amount"] = request.Split.TotalCents, ["split"] = split };
        if (request.Method == PaymentMethod.Pix)
        {
            payment["payment_method"] = "pix";
            payment["pix"] = new JsonObject { ["expires_in"] = (int)Math.Max(60, (request.ExpiresAt - clock.GetUtcNow()).TotalSeconds) };
        }
        else
        {
            payment["payment_method"] = "credit_card";
            payment["credit_card"] = new JsonObject
            {
                ["installments"] = 1,
                ["statement_descriptor"] = options.StatementDescriptor,
                ["operation_type"] = "auth_and_capture",
                ["card_token"] = request.CardToken
            };
        }
        // O Pix da Pagar.me pode exigir documento e telefone do pagador, que a InkLink não coleta: validar no sandbox (T15.06, ponto 8).
        var customer = new JsonObject { ["name"] = request.Payer.Name, ["type"] = "individual", ["code"] = "inklink_client_" + request.ClientId.ToString("N") };
        if (request.Payer.Email is not null) customer["email"] = request.Payer.Email;
        var body = new JsonObject
        {
            ["code"] = request.Code,
            ["closed"] = true,
            ["customer"] = customer,
            ["items"] = new JsonArray(new JsonObject { ["amount"] = request.Split.TotalCents, ["description"] = request.Description, ["quantity"] = 1, ["code"] = request.Code }),
            ["payments"] = new JsonArray(payment)
        };
        var order = await SendAsync(HttpMethod.Post, "orders", body, request.Code, creation: true, cancellationToken)
            ?? throw new ProviderOutcomeUnknownException("Empty order response.");
        return ChargeOf(order["charges"] is JsonArray charges && charges.Count > 0 && charges[0] is JsonObject charge ? charge
            : throw new ProviderOutcomeUnknownException("Order without charge."));
    }

    public async Task<ChargeObservation?> FindAsync(string? externalId, string code, CancellationToken cancellationToken)
    {
        if (externalId is not null)
        {
            var charge = await SendAsync(HttpMethod.Get, "charges/" + Uri.EscapeDataString(externalId), null, null, creation: false, cancellationToken);
            return charge is null ? null : ChargeOf(charge);
        }
        var orders = await SendAsync(HttpMethod.Get, "orders?code=" + Uri.EscapeDataString(code), null, null, creation: false, cancellationToken);
        var order = orders?["data"] is JsonArray data ? data.OfType<JsonObject>().FirstOrDefault(o => Text(o, "code") == code) : null;
        return order?["charges"] is JsonArray found && found.Count > 0 && found[0] is JsonObject first ? ChargeOf(first) : null;
    }

    public async Task<ChargeObservation> CancelAsync(string externalId, CancellationToken cancellationToken)
    {
        var charge = await SendAsync(HttpMethod.Delete, "charges/" + Uri.EscapeDataString(externalId), new JsonObject(), "cancel_" + externalId, creation: false,
            cancellationToken) ?? throw new ProviderRejectedException("Charge not found.");
        return ChargeOf(charge);
    }

    public async Task RefundAsync(string externalId, long amountCents, CancellationToken cancellationToken) =>
        _ = await SendAsync(HttpMethod.Delete, "charges/" + Uri.EscapeDataString(externalId), new JsonObject { ["amount"] = amountCents }, "refund_" + externalId,
            creation: false, cancellationToken) ?? throw new ProviderRejectedException("Charge not found.");

    /// <summary>Autenticidade provisória por HTTP Basic configurado no webhook do painel; falha fechada (decisão 0022, ponto 13).</summary>
    public NotificationHint Translate(NotificationRequest request)
    {
        if (string.IsNullOrEmpty(options.WebhookUser) || string.IsNullOrEmpty(options.WebhookPassword)
            || !request.Headers.TryGetValue("Authorization", out var authorization) || !authorization.StartsWith("Basic ", StringComparison.Ordinal))
            throw new NotificationRejectedException("Missing webhook credentials.");
        var expected = Encoding.ASCII.GetBytes("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(options.WebhookUser + ":" + options.WebhookPassword)));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(authorization), expected)) throw new NotificationRejectedException("Invalid webhook credentials.");
        JsonObject? notice;
        try { notice = JsonNode.Parse(request.Body) as JsonObject; }
        catch (JsonException) { throw new NotificationRejectedException("Invalid notification body."); }
        var eventId = notice is null ? null : Text(notice, "id");
        var type = notice is null ? null : Text(notice, "type");
        if (eventId is null || type is null || notice!["data"] is not JsonObject data) throw new NotificationRejectedException("Invalid notification body.");
        if (type.StartsWith("charge.", StringComparison.Ordinal)) return new(eventId, NotificationKind.Charge, ChargeExternalId: Text(data, "id"), ChargeCode: OrderCode(data));
        if (type.StartsWith("order.", StringComparison.Ordinal))
            return new(eventId, NotificationKind.Charge,
                ChargeExternalId: data["charges"] is JsonArray charges && charges.Count > 0 && charges[0] is JsonObject charge ? Text(charge, "id") : null,
                ChargeCode: Text(data, "code"));
        if (type.StartsWith("recipient.", StringComparison.Ordinal)) return new(eventId, NotificationKind.Recipient, RecipientExternalId: Text(data, "id"));
        return new(eventId, NotificationKind.Unknown);
    }

    private static string? OrderCode(JsonObject charge) => charge["order"] is JsonObject order ? Text(order, "code") : null;

    // Estados de charge da documentação v5; terminais desconhecidos ficam pendentes até a reconciliação consultar de novo.
    public static ChargeObservation ChargeOf(JsonObject charge)
    {
        var id = Text(charge, "id");
        var transaction = charge["last_transaction"] as JsonObject;
        var method = Text(charge, "payment_method");
        var transactionStatus = transaction is null ? null : Text(transaction, "status");
        var paidAt = Date(charge, "paid_at");
        var status = Text(charge, "status") switch
        {
            "paid" or "overpaid" => ChargeStatus.Paid,
            "processing" => ChargeStatus.Processing,
            "failed" when method == "pix" || transactionStatus is "expired" => ChargeStatus.Expired,
            "failed" when method == "credit_card" => ChargeStatus.Refused,
            "failed" => ChargeStatus.Failed,
            "canceled" when paidAt is not null => ChargeStatus.Refunded,
            "canceled" when transactionStatus is "expired" => ChargeStatus.Expired,
            "canceled" => ChargeStatus.Canceled,
            "chargedback" => ChargeStatus.Disputed,
            "refunded" => ChargeStatus.Refunded,
            _ => ChargeStatus.Pending
        };
        FailureReason? failure = status switch
        {
            ChargeStatus.Refused => transaction is not null && Text(transaction, "acquirer_return_code") == "51" ? FailureReason.InsufficientFunds : FailureReason.CardDeclined,
            ChargeStatus.Expired => FailureReason.Expired,
            ChargeStatus.Canceled => FailureReason.Canceled,
            ChargeStatus.Failed => FailureReason.ProviderError,
            _ => null
        };
        var card = transaction?["card"] as JsonObject;
        return new ChargeObservation(status, failure, paidAt, id,
            transaction is null ? null : Text(transaction, "qr_code"), transaction is null ? null : Date(transaction, "expires_at"),
            card is null ? null : Text(card, "brand"), card is null ? null : Text(card, "last_four_digits"));
    }

    // Sem resposta do provedor depois do envio: o resultado só se conhece por reconsulta (decisão 0022, ponto 11).
    private async Task<JsonObject?> SendAsync(HttpMethod method, string path, JsonObject? body, string? idempotencyKey, bool creation, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(options.SecretKey + ":")));
        if (idempotencyKey is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        if (body is not null) request.Content = JsonContent.Create(body, options: Json);
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, cancellationToken); }
        catch (HttpRequestException exception) when (exception.InnerException is SocketException or AuthenticationException || exception.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError)
        {
            throw new ProviderUnavailableException("Payment provider unreachable.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            if (creation) throw new ProviderOutcomeUnknownException("Payment provider did not answer.", exception);
            throw new ProviderUnavailableException("Payment provider did not answer.", exception);
        }
        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity or HttpStatusCode.PreconditionFailed)
                throw new ProviderRejectedException("Payment provider rejected the request: " + (int)response.StatusCode);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new ProviderUnavailableException("Payment provider refused the credentials or rate limited: " + (int)response.StatusCode);
            if (!response.IsSuccessStatusCode)
            {
                if (creation) throw new ProviderOutcomeUnknownException("Payment provider failed: " + (int)response.StatusCode);
                throw new ProviderUnavailableException("Payment provider failed: " + (int)response.StatusCode);
            }
            try { return await response.Content.ReadFromJsonAsync<JsonObject>(Json, cancellationToken); }
            catch (JsonException exception)
            {
                if (creation) throw new ProviderOutcomeUnknownException("Invalid provider response.", exception);
                throw new ProviderUnavailableException("Invalid provider response.", exception);
            }
        }
    }

    private static RecipientStatus RecipientStatusOf(JsonObject recipient)
    {
        var kyc = recipient["kyc_details"] is JsonObject details ? Text(details, "status") : null;
        return Text(recipient, "status") switch
        {
            "active" => RecipientStatus.Active,
            "refused" => RecipientStatus.Refused,
            "suspended" or "blocked" or "inactive" => RecipientStatus.Suspended,
            "affiliation" => RecipientStatus.InReview,
            _ when kyc is "partially_denied" or "denied" => RecipientStatus.Refused,
            _ when kyc is "approved" => RecipientStatus.InReview,
            _ => RecipientStatus.Pending
        };
    }

    private static JsonArray Phones(string phone) =>
        new(new JsonObject { ["ddd"] = phone[..2], ["number"] = phone[2..], ["type"] = phone.Length == 11 ? "mobile" : "landline" });

    private static JsonObject AddressJson(Address address) => new()
    {
        ["street"] = address.Street,
        ["street_number"] = address.Number,
        ["complementary"] = address.Complement ?? "-",
        ["neighborhood"] = address.Neighborhood,
        ["city"] = address.City,
        ["state"] = address.State,
        ["zip_code"] = address.ZipCode,
        ["reference_point"] = "-"
    };

    private static JsonObject PersonJson(Person person, Address address) => new()
    {
        ["name"] = person.Name,
        ["email"] = person.Email,
        ["document"] = person.Document,
        ["type"] = "individual",
        ["birthdate"] = person.Birthdate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        ["monthly_income"] = person.MonthlyIncomeCents,
        ["professional_occupation"] = person.Occupation,
        ["self_declared_legal_representative"] = true,
        ["address"] = AddressJson(address),
        ["phone_numbers"] = Phones(person.Phone)
    };

    private static string? Text(JsonObject value, string property) =>
        value[property] is JsonValue node && node.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static DateTimeOffset? Date(JsonObject value, string property) =>
        Text(value, property) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
}
