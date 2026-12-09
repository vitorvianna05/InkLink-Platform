using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;
using InkLink.Payments.Infrastructure.Providers.PagarMe;
using InkLink.Payments.Infrastructure.Providers.Simulated;

namespace InkLink.Payments.UnitTests;

/// <summary>
/// Contrato comum dos adaptadores (decisão 0022, portabilidade): toda implementação de IPaymentProvider traduz o provedor
/// para os mesmos estados neutros. Um futuro adaptador do Stripe herda esta suíte.
/// </summary>
public abstract class PaymentProviderContract
{
    protected static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    protected abstract IPaymentProvider Provider { get; }
    protected abstract string CardToken(string lastFour);
    protected abstract string RecipientId { get; }

    protected ChargeRequest Request(PaymentMethod method, string? token = null) => new("inklink_" + Guid.NewGuid().ToString("N"), method, Split.Calculate(80000, 1000),
        token, RecipientId, Guid.NewGuid(), new Payer("Alice", "alice@example.com"), Now.AddMinutes(30), "InkLink - atendimento");

    [Fact]
    public async Task Pix_is_pending_with_copy_paste_and_can_be_found_and_canceled()
    {
        var request = Request(PaymentMethod.Pix);
        var created = await Provider.Charges.CreateAsync(request, default);
        Assert.Equal(ChargeStatus.Pending, created.Status);
        Assert.False(string.IsNullOrEmpty(created.PixCopyPaste));
        Assert.False(string.IsNullOrEmpty(created.ExternalId));
        Assert.Equal(ChargeStatus.Pending, (await Provider.Charges.FindAsync(created.ExternalId, request.Code, default))!.Status);
        Assert.Equal(ChargeStatus.Pending, (await Provider.Charges.FindAsync(null, request.Code, default))!.Status);
        var canceled = await Provider.Charges.CancelAsync(created.ExternalId!, default);
        Assert.Equal(ChargeStatus.Canceled, canceled.Status);
        Assert.Equal(FailureReason.Canceled, canceled.Failure);
    }

    [Fact]
    public async Task Approved_card_is_paid_with_masked_card_only()
    {
        var created = await Provider.Charges.CreateAsync(Request(PaymentMethod.Card, CardToken("4242")), default);
        Assert.Equal(ChargeStatus.Paid, created.Status);
        Assert.Equal("4242", created.CardLastFour);
        Assert.Null(created.PixCopyPaste);
    }

    [Fact]
    public async Task Declined_card_is_refused_with_neutral_reason()
    {
        var created = await Provider.Charges.CreateAsync(Request(PaymentMethod.Card, CardToken("0002")), default);
        Assert.Equal(ChargeStatus.Refused, created.Status);
        Assert.Equal(FailureReason.CardDeclined, created.Failure);
    }

    [Fact]
    public async Task Unknown_charge_is_not_found()
    {
        Assert.Null(await Provider.Charges.FindAsync(null, "inklink_" + Guid.NewGuid().ToString("N"), default));
    }

    [Fact]
    public async Task Unauthenticated_notification_is_rejected()
    {
        Assert.Throws<NotificationRejectedException>(() => Provider.Notifications.Translate(new NotificationRequest(new Dictionary<string, string>(), "{}")));
        await Task.CompletedTask;
    }
}

public sealed class SimulatedProviderContractTests : PaymentProviderContract
{
    private readonly SimulatedProvider simulator = new(TimeProvider.System);
    protected override IPaymentProvider Provider => simulator;
    protected override string CardToken(string lastFour) => "sim_visa_" + lastFour;
    protected override string RecipientId => "sim_rp_artist";

    [Fact]
    public async Task Settled_notification_is_signed_and_only_hints_what_to_read_again()
    {
        var created = await simulator.CreateAsync(Request(PaymentMethod.Pix), default);
        var notice = simulator.Settle(created.ExternalId!, ChargeStatus.Paid);
        var hint = simulator.Translate(notice);
        Assert.Equal(NotificationKind.Charge, hint.Kind);
        Assert.Equal(created.ExternalId, hint.ChargeExternalId);
        Assert.Throws<NotificationRejectedException>(() => simulator.Translate(notice with { Body = notice.Body.Replace("sim_ch_", "sim_ch_x", StringComparison.Ordinal) }));
        Assert.Equal(ChargeStatus.Paid, (await simulator.FindAsync(created.ExternalId, "", default))!.Status);
    }

    [Fact]
    public async Task Recipient_with_marked_account_awaits_verification()
    {
        var input = RecipientRulesTests.Person(account: SimulatedProvider.PendingVerificationAccount);
        var profile = RecipientRules.Normalize(input, new DateOnly(2026, 12, 9));
        var created = await simulator.CreateAsync(new RecipientRegistration(Guid.NewGuid(), "inklink_artist", profile), default);
        Assert.Equal(RecipientStatus.Pending, created.Status);
        Assert.NotNull(created.VerificationUrl);
        var active = await simulator.CreateAsync(new RecipientRegistration(Guid.NewGuid(), "inklink_artist", RecipientRules.Normalize(RecipientRulesTests.Person(), new DateOnly(2026, 12, 9))), default);
        Assert.Equal(RecipientStatus.Active, active.Status);
    }
}

/// <summary>Adaptador Pagar.me contra respostas no formato da documentação v5; a validação definitiva acontece no sandbox (T15.06).</summary>
public sealed class PagarMeProviderContractTests : PaymentProviderContract
{
    private readonly FakePagarMe api = new();
    private readonly PagarMeProvider provider;
    private static readonly PagarMeOptions Options = new()
    {
        SecretKey = "sk_test_unit", PublicKey = "pk_test_unit", PlatformRecipientId = "rp_platform", WebhookUser = "inklink-hook", WebhookPassword = new string('p', 32)
    };

    public PagarMeProviderContractTests()
    {
        provider = new PagarMeProvider(new HttpClient(api) { BaseAddress = Options.BaseAddress }, Options, TimeProvider.System);
    }

    protected override IPaymentProvider Provider => provider;
    protected override string CardToken(string lastFour) => "token_" + lastFour;
    protected override string RecipientId => "rp_artist";

    [Fact]
    public async Task Order_carries_absolute_split_with_platform_bearing_fees()
    {
        await provider.CreateAsync(Request(PaymentMethod.Pix), default);
        var split = api.LastOrder!["payments"]![0]!["split"]!.AsArray();
        Assert.Equal(72000, split[0]!["amount"]!.GetValue<long>());
        Assert.Equal("rp_artist", split[0]!["recipient_id"]!.GetValue<string>());
        Assert.False(split[0]!["options"]!["charge_processing_fee"]!.GetValue<bool>());
        Assert.Equal(8000, split[1]!["amount"]!.GetValue<long>());
        Assert.Equal("rp_platform", split[1]!["recipient_id"]!.GetValue<string>());
        Assert.True(split[1]!["options"]!["charge_processing_fee"]!.GetValue<bool>());
        Assert.True(split[1]!["options"]!["liable"]!.GetValue<bool>());
        Assert.Equal("flat", split[0]!["type"]!.GetValue<string>());
        Assert.Equal(api.LastIdempotencyKey, api.LastOrder["code"]!.GetValue<string>());
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("sk_test_unit:")), api.LastAuthorization);
    }

    [Fact]
    public void Webhook_requires_configured_basic_credentials_and_maps_event_types()
    {
        var header = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("inklink-hook:" + new string('p', 32)));
        var body = """{"id":"hook_1","type":"charge.paid","data":{"id":"ch_1","order":{"code":"inklink_x"}}}""";
        var hint = provider.Translate(new NotificationRequest(new Dictionary<string, string> { ["Authorization"] = header }, body));
        Assert.Equal(new NotificationHint("hook_1", NotificationKind.Charge, "ch_1", "inklink_x"), hint);
        Assert.Throws<NotificationRejectedException>(() => provider.Translate(new NotificationRequest(new Dictionary<string, string> { ["Authorization"] = header + "x" }, body)));
        var recipient = provider.Translate(new NotificationRequest(new Dictionary<string, string> { ["Authorization"] = header },
            """{"id":"hook_2","type":"recipient.updated","data":{"id":"rp_artist"}}"""));
        Assert.Equal(NotificationKind.Recipient, recipient.Kind);
        Assert.Equal(NotificationKind.Unknown, provider.Translate(new NotificationRequest(new Dictionary<string, string> { ["Authorization"] = header },
            """{"id":"hook_3","type":"invoice.created","data":{"id":"in_1"}}""")).Kind);
    }

    [Theory]
    [InlineData("paid", "pix", null, null, ChargeStatus.Paid)]
    [InlineData("pending", "pix", null, null, ChargeStatus.Pending)]
    [InlineData("failed", "pix", "expired", null, ChargeStatus.Expired)]
    [InlineData("failed", "credit_card", "not_authorized", "51", ChargeStatus.Refused)]
    [InlineData("canceled", "pix", null, null, ChargeStatus.Canceled)]
    [InlineData("chargedback", "credit_card", null, null, ChargeStatus.Disputed)]
    [InlineData("processing", "credit_card", null, null, ChargeStatus.Processing)]
    public void Charge_states_map_to_neutral_states(string status, string method, string? transaction, string? acquirer, ChargeStatus expected)
    {
        var charge = new JsonObject
        {
            ["id"] = "ch_1", ["status"] = status, ["payment_method"] = method,
            ["last_transaction"] = new JsonObject { ["status"] = transaction, ["acquirer_return_code"] = acquirer }
        };
        var observed = PagarMeProvider.ChargeOf(charge);
        Assert.Equal(expected, observed.Status);
        if (acquirer == "51") Assert.Equal(FailureReason.InsufficientFunds, observed.Failure);
    }

    [Fact]
    public async Task Server_failure_after_sending_is_an_unknown_outcome_and_rejection_is_definitive()
    {
        api.NextStatus = HttpStatusCode.InternalServerError;
        await Assert.ThrowsAsync<ProviderOutcomeUnknownException>(() => provider.CreateAsync(Request(PaymentMethod.Pix), default));
        api.NextStatus = HttpStatusCode.UnprocessableEntity;
        await Assert.ThrowsAsync<ProviderRejectedException>(() => provider.CreateAsync(Request(PaymentMethod.Pix), default));
        api.NextStatus = HttpStatusCode.Unauthorized;
        await Assert.ThrowsAsync<ProviderUnavailableException>(() => provider.CreateAsync(Request(PaymentMethod.Pix), default));
    }

    [Fact]
    public void Configuration_requires_keys_platform_recipient_and_webhook_credentials()
    {
        Assert.Throws<InvalidOperationException>(() => new PagarMeOptions { SecretKey = "sk", PublicKey = "pk", PlatformRecipientId = "rp_x" }.Validate());
        Options.Validate();
    }

    /// <summary>API simulada no formato da documentação v5 (orders, charges e cancelamento).</summary>
    private sealed class FakePagarMe : HttpMessageHandler
    {
        private readonly Dictionary<string, JsonObject> charges = [];
        private readonly Dictionary<string, string> codes = [];
        public JsonObject? LastOrder { get; private set; }
        public string? LastIdempotencyKey { get; private set; }
        public string? LastAuthorization { get; private set; }
        public HttpStatusCode? NextStatus { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastAuthorization = request.Headers.Authorization?.ToString();
            if (NextStatus is { } status) { NextStatus = null; return new HttpResponseMessage(status); }
            var path = request.RequestUri!.AbsolutePath.Replace("/core/v5/", "", StringComparison.Ordinal);
            if (request.Method == HttpMethod.Post && path == "orders")
            {
                LastIdempotencyKey = request.Headers.TryGetValues("Idempotency-Key", out var keys) ? keys.Single() : null;
                var order = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
                LastOrder = order;
                var payment = order["payments"]![0]!;
                var method = payment["payment_method"]!.GetValue<string>();
                var id = "ch_" + Guid.NewGuid().ToString("N");
                JsonObject transaction;
                string state;
                if (method == "pix")
                {
                    state = "pending";
                    transaction = new JsonObject { ["status"] = "waiting_payment", ["qr_code"] = "00020126pagarme", ["expires_at"] = DateTimeOffset.UtcNow.AddMinutes(30).ToString("O") };
                }
                else
                {
                    var token = payment["credit_card"]!["card_token"]!.GetValue<string>();
                    var last = token[^4..];
                    state = last == "0002" ? "failed" : "paid";
                    transaction = new JsonObject
                    {
                        ["status"] = state == "paid" ? "captured" : "not_authorized", ["acquirer_return_code"] = state == "paid" ? "00" : "05",
                        ["card"] = new JsonObject { ["brand"] = "Visa", ["last_four_digits"] = last }
                    };
                }
                var charge = new JsonObject
                {
                    ["id"] = id, ["code"] = order["code"]!.GetValue<string>(), ["status"] = state, ["payment_method"] = method,
                    ["paid_at"] = state == "paid" ? DateTimeOffset.UtcNow.ToString("O") : null, ["last_transaction"] = transaction
                };
                charges[id] = charge;
                codes[order["code"]!.GetValue<string>()] = id;
                return Json(new JsonObject { ["id"] = "or_1", ["code"] = order["code"]!.GetValue<string>(), ["charges"] = new JsonArray(charge.DeepClone()) });
            }
            if (request.Method == HttpMethod.Get && path == "orders")
            {
                var code = Uri.UnescapeDataString(request.RequestUri.Query.Replace("?code=", "", StringComparison.Ordinal));
                var data = new JsonArray();
                if (codes.TryGetValue(code, out var found)) data.Add(new JsonObject { ["code"] = code, ["charges"] = new JsonArray(charges[found].DeepClone()) });
                return Json(new JsonObject { ["data"] = data });
            }
            if (path.StartsWith("charges/", StringComparison.Ordinal))
            {
                var id = path["charges/".Length..];
                if (!charges.TryGetValue(id, out var charge)) return new HttpResponseMessage(HttpStatusCode.NotFound);
                if (request.Method == HttpMethod.Delete && charge["status"]!.GetValue<string>() == "pending") charge["status"] = "canceled";
                return Json(charge.DeepClone().AsObject());
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(JsonObject body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
