using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using InkLink.Engagements.Application.Negotiations;
using InkLink.Engagements.Application.Payments;
using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Notifications;
using InkLink.Payments.Application.Reconciliation;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;
using InkLink.Payments.Infrastructure.Providers.Simulated;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace InkLink.Payments.IntegrationTests;

[Collection("payments")]
public sealed class PaymentsApiTests(PaymentsFixture fixture)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static RecipientInput Recipient(string account = "123456") => new("cpf", "529.982.247-25", "Bob Artista", null, "bob@example.com", "(11) 98765-4321",
        new DateOnly(1990, 5, 10), 5000m, null, "Tatuador", new AddressInput("Rua A", "100", null, "Centro", "São Paulo", "SP", "01001-000"), null,
        new BankAccountInput("Bob Artista", "341", "1234", null, account, "7", "checking"));

    private static Task<HttpResponseMessage> PostAsync<T>(HttpClient http, string path, T body, Guid? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return http.SendAsync(request);
    }

    private static async Task<string> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>();

    private async Task EnsureRecipientAsync(string artist = "bob")
    {
        await using var db = fixture.CreateOwnerContext();
        var account = fixture.Base.Accounts[artist];
        if (await db.Recipients.AnyAsync(r => r.ArtistAccountId == account)) return;
        using var http = fixture.Client(artist);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(http, "/api/v1/payments/recipients/me", Recipient())).StatusCode);
    }

    private async Task<(EngagementView Engagement, ProposalView Proposal)> ProposalAsync(decimal amount = 800, string client = "alice")
    {
        await EnsureRecipientAsync();
        using var catalog = fixture.Base.Catalog.CreateClient(); catalog.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("bob"));
        var published = await catalog.PutAsJsonAsync("/api/v2/artists/me", new { name = "Bob Pagamentos", city = "São Paulo", biography = "Portfólio", styles = new[] { "Blackwork" }, startingPrice = 300 });
        Assert.True(published.IsSuccessStatusCode);
        var artist = (await published.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
        using var customer = fixture.Base.Engagements.CreateClient(); customer.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token(client));
        using var bob = fixture.Base.Engagements.CreateClient(); bob.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("bob"));
        var request = await PostAsync(customer, "/api/v2/engagements", new RequestInput(artist, "Projeto pago", "Braço", 10));
        Assert.Equal(HttpStatusCode.Created, request.StatusCode);
        var engagement = (await request.Content.ReadFromJsonAsync<EngagementView>())!;
        var proposal = await PostAsync(bob, $"/api/v2/engagements/{engagement.Id}/proposals", new ProposalInput("Sessão", amount));
        Assert.Equal(HttpStatusCode.Created, proposal.StatusCode);
        return (engagement, (await proposal.Content.ReadFromJsonAsync<ProposalView>())!);
    }

    private async Task<string> ProposalStateAsync(Guid engagement, Guid proposal)
    {
        using var http = fixture.Base.Engagements.CreateClient(); http.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("bob"));
        return (await http.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{engagement}/proposals/{proposal}"))!.State;
    }

    private async Task<int> ProcessNotificationsAsync()
    {
        using var scope = fixture.Host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ProcessNotifications>().RunAsync(50, default);
    }

    private async Task<ReconciliationReport> ReconcileAsync()
    {
        using var scope = fixture.Host.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ReconcileCharges>().RunAsync(default);
    }

    /// <summary>Entrega o evento gravado na Outbox ao consumidor do Engagements, validando o contrato entre os dois serviços.</summary>
    private async Task DeliverAsync(Guid chargeId, string type)
    {
        await using var db = fixture.CreateOwnerContext();
        var outbox = await db.Outbox.AsNoTracking().SingleAsync(e => e.ChargeId == chargeId && e.Type == type);
        var envelope = JsonSerializer.Deserialize<PaymentEnvelope>(outbox.Payload, Json)!;
        using var scope = fixture.Base.Engagements.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RecordPayment>().ExecuteAsync(envelope, default);
    }

    [Fact]
    public async Task Configuration_exposes_limits_fee_and_tokenization_module()
    {
        using var anonymous = fixture.Client(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/payments/configuration")).StatusCode);
        using var http = fixture.Client("carol");
        var configuration = (await http.GetFromJsonAsync<PaymentsConfigurationView>("/api/v1/payments/configuration"))!;
        Assert.Equal(new PaymentsConfigurationView(100m, 9999999.99m, "BRL", 1000, new CardTokenizationView("simulated", null)), configuration);
    }

    [Fact]
    public async Task Recipient_registration_is_validated_masked_idempotent_and_exposed_to_engagements()
    {
        using var carol = fixture.Client("carol");
        var forbidden = await carol.GetAsync("/api/v1/payments/recipients/me");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("payments.artist_required", await CodeAsync(forbidden));

        using var alice = fixture.Client("alice");
        await using (var db = fixture.CreateOwnerContext())
            await db.Recipients.Where(r => r.ArtistAccountId == fixture.Base.Accounts["alice"]).ExecuteDeleteAsync();
        Assert.Equal("notStarted", (await alice.GetFromJsonAsync<RecipientView>("/api/v1/payments/recipients/me"))!.Status);
        var invalid = await PostAsync(alice, "/api/v1/payments/recipients/me", Recipient() with { Document = "123.456.789-00" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.NotNull((await invalid.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!["document"]);

        var key = Guid.NewGuid();
        var created = await PostAsync(alice, "/api/v1/payments/recipients/me", Recipient(SimulatedProvider.PendingVerificationAccount), key);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadAsStringAsync();
        Assert.DoesNotContain("52998224725", body, StringComparison.Ordinal);
        Assert.DoesNotContain("0000001", body, StringComparison.Ordinal);
        var view = JsonSerializer.Deserialize<RecipientView>(body, Json)!;
        Assert.Equal("pending", view.Status); Assert.False(view.CanReceive); Assert.Equal("cpf", view.DocumentType);
        Assert.Equal(new BankAccountView("341", "0001"), view.BankAccount);
        Assert.NotNull(view.VerificationUrl);
        var repeated = await PostAsync(alice, "/api/v1/payments/recipients/me", Recipient(SimulatedProvider.PendingVerificationAccount), key);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        var conflict = await PostAsync(alice, "/api/v1/payments/recipients/me", Recipient(SimulatedProvider.PendingVerificationAccount));
        Assert.Equal("payments.recipient_already_exists", await CodeAsync(conflict));
        Assert.Equal("payments.idempotency_conflict", await CodeAsync(await PostAsync(alice, "/api/v1/payments/recipients/me", Recipient("999999"), key)));

        var link = await alice.PostAsync("/api/v1/payments/recipients/me/verification-link", null);
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        Assert.NotNull((await link.Content.ReadFromJsonAsync<VerificationLinkView>())!.VerificationUrl);

        using var service = fixture.Client(null);
        var status = $"/api/v1/internal/recipients/{fixture.Base.Accounts["alice"]}/status";
        Assert.Equal(HttpStatusCode.Unauthorized, (await service.GetAsync(status)).StatusCode);
        service.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("svc", "service", "inklink-scheduling", "payments.recipient-status.read"));
        Assert.Equal(HttpStatusCode.Forbidden, (await service.GetAsync(status)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await alice.GetAsync(status)).StatusCode);
        service.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("svc", "service", "inklink-engagements", "payments.recipient-status.read"));
        Assert.Equal(new RecipientStatusView(fixture.Base.Accounts["alice"], "pending", false), await service.GetFromJsonAsync<RecipientStatusView>(status));

        // O simulador aprova a verificação 30 segundos depois; a leitura reconsulta o provedor.
        fixture.Clock.Advance(TimeSpan.FromSeconds(31));
        try
        {
            var active = (await alice.GetFromJsonAsync<RecipientView>("/api/v1/payments/recipients/me"))!;
            Assert.Equal("active", active.Status); Assert.True(active.CanReceive);
            Assert.Equal(HttpStatusCode.Conflict, (await alice.PostAsync("/api/v1/payments/recipients/me/verification-link", null)).StatusCode);
            Assert.True((await service.GetFromJsonAsync<RecipientStatusView>(status))!.CanReceive);
        }
        finally { fixture.Clock.Reset(); }
        var unknown = $"/api/v1/internal/recipients/{Guid.NewGuid()}/status";
        Assert.Equal("notStarted", (await service.GetFromJsonAsync<RecipientStatusView>(unknown))!.Status);
    }

    [Fact]
    public async Task Pix_charge_holds_proposal_and_paid_notification_completes_acceptance()
    {
        var (e, p) = await ProposalAsync(800);
        using var alice = fixture.Client("alice"); using var bob = fixture.Client("bob"); using var carol = fixture.Client("carol");
        var key = Guid.NewGuid();
        var input = new ChargeInput(e.Id, p.Id, "pix", null);
        var created = await PostAsync(alice, "/api/v1/payments/charges", input, key);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var charge = (await created.Content.ReadFromJsonAsync<ChargeView>(Json))!;
        Assert.Equal($"/api/v1/payments/charges/{charge.Id}", created.Headers.Location!.OriginalString);
        Assert.Equal("pending", charge.Status);
        Assert.Equal(new AmountView(800m, 80m, 720m, "BRL"), charge.Amount);
        Assert.Equal(1000, charge.FeeBasisPoints);
        Assert.NotNull(charge.Pix); Assert.Null(charge.Card);
        Assert.Equal("PaymentPending", await ProposalStateAsync(e.Id, p.Id));

        var repeated = await PostAsync(alice, "/api/v1/payments/charges", input, key);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(charge.Id, (await repeated.Content.ReadFromJsonAsync<ChargeView>(Json))!.Id);
        Assert.Equal("payments.idempotency_conflict", await CodeAsync(await PostAsync(alice, "/api/v1/payments/charges", input with { Method = "card", CardToken = "sim_visa_4242" }, key)));
        var second = await PostAsync(alice, "/api/v1/payments/charges", input);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var problem = (await second.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("payments.charge_in_progress", problem["code"]!.GetValue<string>());
        Assert.Equal(charge.Id, problem["activeChargeId"]!.GetValue<Guid>());

        var artistView = (await bob.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!;
        Assert.Null(artistView.Pix); Assert.Equal(charge.Amount, artistView.Amount);
        Assert.Equal(HttpStatusCode.NotFound, (await carol.GetAsync($"/api/v1/payments/charges/{charge.Id}")).StatusCode);
        Assert.Single((await alice.GetFromJsonAsync<Application.Page<ChargeView>>($"/api/v1/payments/charges?engagementId={e.Id}", Json))!.Items);
        Assert.Empty((await carol.GetFromJsonAsync<Application.Page<ChargeView>>($"/api/v1/payments/charges?engagementId={e.Id}", Json))!.Items);

        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(bob, $"/api/v1/payments/simulator/charges/{charge.Id}/outcome", new { outcome = "paid" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(alice, $"/api/v1/payments/simulator/charges/{charge.Id}/outcome", new { outcome = "paid" })).StatusCode);
        Assert.Equal("pending", (await alice.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!.Status);
        Assert.True(await ProcessNotificationsAsync() >= 1);
        var paid = (await alice.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!;
        Assert.Equal("paid", paid.Status); Assert.NotNull(paid.PaidAt); Assert.Null(paid.Pix);

        await DeliverAsync(charge.Id, PaymentEvents.PaidType);
        using var engagements = fixture.Base.Engagements.CreateClient(); engagements.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("alice"));
        var agreed = (await engagements.GetFromJsonAsync<EngagementView>($"/api/v2/engagements/{e.Id}"))!;
        Assert.Equal("Agreed", agreed.State); Assert.Equal("Accepted", agreed.CurrentProposal!.State); Assert.Equal(paid.PaidAt, agreed.CurrentProposal.AcceptedAt);

        await using var db = fixture.CreateOwnerContext();
        var payload = (await db.Outbox.AsNoTracking().SingleAsync(o => o.ChargeId == charge.Id && o.Type == PaymentEvents.PaidType)).Payload;
        Assert.DoesNotContain("copyPaste", payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Simulated", payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Card_outcomes_and_cancellation_release_or_complete_the_proposal()
    {
        using var alice = fixture.Client("alice");
        var (declined, declinedProposal) = await ProposalAsync(500);
        var refused = await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(declined.Id, declinedProposal.Id, "card", "sim_visa_0002"));
        Assert.Equal(HttpStatusCode.Created, refused.StatusCode);
        var refusedView = (await refused.Content.ReadFromJsonAsync<ChargeView>(Json))!;
        Assert.Equal("refused", refusedView.Status); Assert.Equal("cardDeclined", refusedView.FailureReason);
        Assert.Equal(new CardView("visa", "0002"), refusedView.Card);
        Assert.Equal("Pending", await ProposalStateAsync(declined.Id, declinedProposal.Id));
        await DeliverAsync(refusedView.Id, PaymentEvents.FailedType);
        Assert.Equal("Pending", await ProposalStateAsync(declined.Id, declinedProposal.Id));

        var missingToken = await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(declined.Id, declinedProposal.Id, "card", null));
        Assert.Equal(HttpStatusCode.BadRequest, missingToken.StatusCode);
        Assert.NotNull((await missingToken.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!["cardToken"]);

        var pending = (await (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(declined.Id, declinedProposal.Id, "card", "sim_elo_3220")))
            .Content.ReadFromJsonAsync<ChargeView>(Json))!;
        Assert.Equal("pending", pending.Status);
        using var bob = fixture.Client("bob");
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/v1/payments/charges/{pending.Id}/cancellation", null)).StatusCode);
        var canceled = await alice.PostAsync($"/api/v1/payments/charges/{pending.Id}/cancellation", null);
        Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
        Assert.Equal("canceled", (await canceled.Content.ReadFromJsonAsync<ChargeView>(Json))!.Status);
        Assert.Equal("Pending", await ProposalStateAsync(declined.Id, declinedProposal.Id));
        Assert.Equal("payments.charge_not_cancelable", await CodeAsync(await alice.PostAsync($"/api/v1/payments/charges/{pending.Id}/cancellation", null)));

        var approved = (await (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(declined.Id, declinedProposal.Id, "card", "sim_mastercard_4242")))
            .Content.ReadFromJsonAsync<ChargeView>(Json))!;
        Assert.Equal("paid", approved.Status);
        Assert.Equal(new AmountView(500m, 50m, 450m, "BRL"), approved.Amount);
        await DeliverAsync(approved.Id, PaymentEvents.PaidType);
        Assert.Equal("Accepted", await ProposalStateAsync(declined.Id, declinedProposal.Id));
        Assert.Equal(3, (await alice.GetFromJsonAsync<Application.Page<ChargeView>>($"/api/v1/payments/charges?engagementId={declined.Id}", Json))!.Total);
    }

    [Fact]
    public async Task Charges_require_participant_payable_proposal_active_recipient_and_limits()
    {
        using var alice = fixture.Client("alice"); using var bob = fixture.Client("bob");
        var (e, p) = await ProposalAsync(800);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(bob, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))).StatusCode);
        using var carol = fixture.Client("carol");
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(carol, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "boleto", null))).StatusCode);

        await using (var db = fixture.CreateOwnerContext())
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE payments.recipients SET \"Status\" = 'Suspended' WHERE \"ArtistAccountId\" = {fixture.Base.Accounts["bob"]}");
        try
        {
            var inactive = await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null));
            Assert.Equal("payments.recipient_inactive", await CodeAsync(inactive));
            Assert.Equal("Pending", await ProposalStateAsync(e.Id, p.Id));
        }
        finally
        {
            await using var db = fixture.CreateOwnerContext();
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE payments.recipients SET \"Status\" = 'Active' WHERE \"ArtistAccountId\" = {fixture.Base.Accounts["bob"]}");
        }

        // Proposta anterior ao mínimo da decisão 0022, gravada antes da regra de apresentação.
        Guid legacy;
        await using (var engagements = fixture.Base.CreateOwnerContext())
        {
            var engagement = await engagements.Engagements.SingleAsync(x => x.Id == e.Id);
            var old = await engagements.Proposals.SingleAsync(x => x.Id == p.Id);
            var proposal = InkLink.Engagements.Domain.Proposal.Create(e.Id, Guid.NewGuid(), "legacy", "Antiga", 50m, DateTimeOffset.UtcNow);
            engagement.Present(proposal, old); engagements.Proposals.Add(proposal); await engagements.SaveChangesAsync();
            legacy = proposal.Id;
        }
        var low = await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, legacy, "pix", null));
        Assert.Equal("payments.amount_out_of_range", await CodeAsync(low));
        Assert.Equal("Pending", await ProposalStateAsync(e.Id, legacy));
        Assert.Equal("payments.proposal_not_payable", await CodeAsync(await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))));

        using var unavailable = new PaymentsHost(fixture, engagementsUnavailable: true);
        using var down = fixture.Client("alice", unavailable);
        var failure = await PostAsync(down, "/api/v1/payments/charges", new ChargeInput(e.Id, legacy, "pix", null));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.Equal("payments.dependency_unavailable", await CodeAsync(failure));
        await using var check = fixture.CreateOwnerContext();
        Assert.False(await check.Charges.AnyAsync(c => c.ProposalId == legacy || c.ProposalId == p.Id));
    }

    [Fact]
    public async Task Notifications_require_authenticity_and_are_recorded_once()
    {
        var (e, p) = await ProposalAsync(300);
        using var alice = fixture.Client("alice");
        var charge = (await (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))).Content.ReadFromJsonAsync<ChargeView>(Json))!;
        await using var db = fixture.CreateOwnerContext();
        var externalId = (await db.Charges.AsNoTracking().SingleAsync(c => c.Id == charge.Id)).ExternalId!;
        var simulator = fixture.Host.Services.GetRequiredService<SimulatedProvider>();
        var notice = simulator.Settle(externalId, ChargeStatus.Paid);
        using var anonymous = fixture.Client(null);
        var forged = new StringContent(notice.Body, System.Text.Encoding.UTF8, "application/json");
        forged.Headers.Add(SimulatedProvider.SignatureHeader, new string('0', 64));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync("/api/v1/payments/notifications/simulated", forged)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.PostAsync("/api/v1/payments/notifications/stripe", new StringContent("{}"))).StatusCode);
        for (var i = 0; i < 2; i++)
        {
            var content = new StringContent(notice.Body, System.Text.Encoding.UTF8, "application/json");
            content.Headers.Add(SimulatedProvider.SignatureHeader, notice.Headers[SimulatedProvider.SignatureHeader]);
            Assert.Equal(HttpStatusCode.OK, (await anonymous.PostAsync("/api/v1/payments/notifications/simulated", content)).StatusCode);
        }
        var eventId = JsonNode.Parse(notice.Body)!["EventId"]!.GetValue<string>();
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.EventId == eventId));
        await ProcessNotificationsAsync();
        Assert.Equal("paid", (await alice.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!.Status);
        Assert.Equal("charge_paid", (await db.Notifications.AsNoTracking().SingleAsync(n => n.EventId == eventId)).Outcome);
        var tooLarge = new StringContent(new string('x', 70 * 1024));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await anonymous.PostAsync("/api/v1/payments/notifications/simulated", tooLarge)).StatusCode);
    }

    [Fact]
    public async Task Reconciliation_expires_pending_pix_and_refunds_late_payment()
    {
        using var alice = fixture.Client("alice");
        var (e, p) = await ProposalAsync(400);
        var charge = (await (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))).Content.ReadFromJsonAsync<ChargeView>(Json))!;
        fixture.Clock.Advance(TimeSpan.FromMinutes(33));
        try
        {
            await ReconcileAsync();
            var expired = (await alice.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!;
            Assert.Equal("expired", expired.Status); Assert.Equal("expired", expired.FailureReason);
        }
        finally { fixture.Clock.Reset(); }
        await DeliverAsync(charge.Id, PaymentEvents.FailedType);
        Assert.Equal("Pending", await ProposalStateAsync(e.Id, p.Id));

        // Pagamento confirmado depois de a cobrança terminar como falha: o estado não muda e o reembolso é integral.
        var late = (await (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))).Content.ReadFromJsonAsync<ChargeView>(Json))!;
        await using var db = fixture.CreateOwnerContext();
        var externalId = (await db.Charges.AsNoTracking().SingleAsync(c => c.Id == late.Id)).ExternalId!;
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE payments.charges SET \"Status\" = 'Expired', \"FailureReason\" = 'Expired' WHERE \"Id\" = {late.Id}");
        fixture.Host.Services.GetRequiredService<SimulatedProvider>().Settle(externalId, ChargeStatus.Paid);
        using (var scope = fixture.Host.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ObserveCharge>().ApplyAsync(late.Id, new ChargeObservation(ChargeStatus.Paid, PaidAt: DateTimeOffset.UtcNow), default);
        var flagged = await db.Charges.AsNoTracking().SingleAsync(c => c.Id == late.Id);
        Assert.Equal(ChargeStatus.Expired, flagged.Status); Assert.Equal(LateRefund.Required, flagged.LateRefund);
        Assert.False(await db.Outbox.AnyAsync(o => o.ChargeId == late.Id && o.Type == PaymentEvents.PaidType));
        var report = await ReconcileAsync();
        Assert.True(report.Refunded >= 1);
        Assert.Equal(LateRefund.Completed, (await db.Charges.AsNoTracking().SingleAsync(c => c.Id == late.Id)).LateRefund);
        Assert.Equal(ChargeStatus.Refunded, (await fixture.Host.Services.GetRequiredService<SimulatedProvider>().FindAsync(externalId, "", default))!.Status);
    }

    [Fact]
    public async Task Reconciliation_recovers_a_lost_paid_notification_before_expiry()
    {
        using var alice = fixture.Client("alice");
        var (e, p) = await ProposalAsync(350);
        var charge = (await (await PostAsync(alice, "/api/v1/payments/charges", new ChargeInput(e.Id, p.Id, "pix", null))).Content.ReadFromJsonAsync<ChargeView>(Json))!;
        await using (var db = fixture.CreateOwnerContext())
        {
            var externalId = (await db.Charges.AsNoTracking().SingleAsync(c => c.Id == charge.Id)).ExternalId!;
            // O banco confirma o Pix, mas a notificação nunca chega ao Payments.
            _ = fixture.Host.Services.GetRequiredService<SimulatedProvider>().Settle(externalId, ChargeStatus.Paid);
        }
        await ReconcileAsync();
        Assert.Equal("pending", (await alice.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!.Status);
        fixture.Clock.Advance(TimeSpan.FromMinutes(4));
        try
        {
            await ReconcileAsync();
            Assert.Equal("paid", (await alice.GetFromJsonAsync<ChargeView>($"/api/v1/payments/charges/{charge.Id}", Json))!.Status);
        }
        finally { fixture.Clock.Reset(); }
        await DeliverAsync(charge.Id, PaymentEvents.PaidType);
        Assert.Equal("Accepted", await ProposalStateAsync(e.Id, p.Id));
    }

    [Fact]
    public async Task Database_enforces_one_active_charge_per_proposal_and_private_permissions()
    {
        await using var connection = new NpgsqlConnection(fixture.AppConnection); await connection.OpenAsync();
        await using var command = new NpgsqlCommand("CREATE TABLE payments.forbidden(id uuid)", connection);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
        await using var db = fixture.CreateOwnerContext();
        var indexes = await db.Database.SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE schemaname = 'payments' AND indexname = 'IX_charges_active_proposal'").ToListAsync();
        Assert.Contains("WHERE", Assert.Single(indexes), StringComparison.Ordinal);
        using var http = fixture.Client();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready")).StatusCode);
        var openapi = (await http.GetFromJsonAsync<JsonObject>("/openapi/v1.json"))!;
        var charges = openapi["paths"]!["/api/v1/payments/charges"]!["post"]!;
        Assert.Contains(charges["parameters"]!.AsArray(), parameter => parameter!["name"]!.GetValue<string>() == "Idempotency-Key");
        Assert.NotNull(openapi["paths"]!["/api/v1/payments/notifications/{provider}"]);
    }
}
