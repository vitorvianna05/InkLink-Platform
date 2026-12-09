using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using InkLink.Engagements.Application.Negotiations;
using InkLink.Engagements.Application.Payments;
using InkLink.Engagements.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace InkLink.Engagements.IntegrationTests;

/// <summary>Aceite com pagamento (P15): reserva técnica, eventos do Payments e verificação do recebedor na apresentação.</summary>
[Collection("engagements")]
public sealed class PaymentHoldApiTests(EngagementFixture fixture)
{
    private HttpClient Client(string user = "alice")
    {
        var http = fixture.Engagements.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token(user));
        return http;
    }

    private HttpClient Service(string client = "inklink-payments", string scope = "engagements.payment-hold.write")
    {
        var http = fixture.Engagements.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("payments-service", "service", client, scope));
        return http;
    }

    private static string HoldPath(Guid engagement, Guid proposal) => $"/api/v1/internal/engagements/{engagement}/proposals/{proposal}/payment-hold";

    private static Task<HttpResponseMessage> PostAsync<T>(HttpClient http, string path, T input, Guid? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(input) };
        request.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return http.SendAsync(request);
    }

    private async Task<(EngagementView Engagement, ProposalView Proposal)> NegotiatingAsync(decimal amount = 800)
    {
        using var catalog = fixture.Catalog.CreateClient(); catalog.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("bob"));
        var published = await catalog.PutAsJsonAsync("/api/v2/artists/me", new { name = "Artista bob", city = "São Paulo", biography = "Portfólio", styles = new[] { "Blackwork" }, startingPrice = 300 });
        Assert.True(published.IsSuccessStatusCode);
        var artist = (await published.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
        using var client = Client(); using var bob = Client("bob");
        var created = await PostAsync(client, "/api/v2/engagements", new RequestInput(artist, "Ideia", "Braço", 12));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var engagement = (await created.Content.ReadFromJsonAsync<EngagementView>())!;
        var presented = await PostAsync(bob, $"/api/v2/engagements/{engagement.Id}/proposals", new ProposalInput("Sessão", amount));
        Assert.Equal(HttpStatusCode.Created, presented.StatusCode);
        return (engagement, (await presented.Content.ReadFromJsonAsync<ProposalView>())!);
    }

    private async Task RecordAsync(PaymentEnvelope envelope)
    {
        using var scope = fixture.Engagements.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RecordPayment>().ExecuteAsync(envelope, default);
    }

    private static async Task<string> CodeAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>();

    [Fact]
    public async Task Direct_acceptance_is_retired_and_points_to_payments()
    {
        var (e, p) = await NegotiatingAsync();
        using var client = Client();
        var response = await client.PutAsync($"/api/v2/engagements/{e.Id}/proposals/{p.Id}/acceptance", null);
        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("engagements.direct_acceptance_retired", problem["code"]!.GetValue<string>());
        Assert.Contains("/api/v1/payments/charges", problem["title"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Equal("Pending", (await client.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{e.Id}/proposals/{p.Id}"))!.State);
    }

    [Fact]
    public async Task Internal_hold_requires_the_payments_client_and_scope()
    {
        var (e, p) = await NegotiatingAsync();
        var input = new PaymentHoldInput(Guid.CreateVersion7(), e.ClientId);
        using var anonymous = fixture.Engagements.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(HoldPath(e.Id, p.Id), input)).StatusCode);
        using var user = Client();
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PutAsJsonAsync(HoldPath(e.Id, p.Id), input)).StatusCode);
        using var otherClient = Service("inklink-scheduling");
        Assert.Equal(HttpStatusCode.Forbidden, (await otherClient.PutAsJsonAsync(HoldPath(e.Id, p.Id), input)).StatusCode);
        using var otherScope = Service(scope: "engagements.scheduling-context.read");
        Assert.Equal(HttpStatusCode.Forbidden, (await otherScope.PutAsJsonAsync(HoldPath(e.Id, p.Id), input)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherScope.DeleteAsync(HoldPath(e.Id, p.Id) + "/" + input.ChargeId)).StatusCode);
        using var gateway = fixture.Gateway(); using var proxied = gateway.CreateClient();
        proxied.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("payments-service", "service", "inklink-payments", "engagements.payment-hold.write"));
        Assert.Equal(HttpStatusCode.NotFound, (await proxied.PutAsJsonAsync(HoldPath(e.Id, p.Id), input)).StatusCode);
        Assert.Equal("Pending", (await user.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{e.Id}/proposals/{p.Id}"))!.State);
    }

    [Fact]
    public async Task Hold_blocks_replacement_and_closure_until_the_charge_is_released()
    {
        var (e, p) = await NegotiatingAsync();
        using var service = Service(); using var client = Client(); using var artist = Client("bob");
        var charge = Guid.CreateVersion7();
        var held = await service.PutAsJsonAsync(HoldPath(e.Id, p.Id), new PaymentHoldInput(charge, e.ClientId));
        Assert.Equal(HttpStatusCode.OK, held.StatusCode);
        Assert.Equal("no-store", held.Headers.CacheControl!.ToString());
        var view = (await held.Content.ReadFromJsonAsync<PaymentHoldView>())!;
        Assert.Equal(new PaymentHoldView(e.Id, p.Id, e.ClientId, e.ArtistAccountId, 800m, "BRL", 3), view);
        Assert.Equal(view, await (await service.PutAsJsonAsync(HoldPath(e.Id, p.Id), new PaymentHoldInput(charge, e.ClientId))).Content.ReadFromJsonAsync<PaymentHoldView>());

        var competing = await service.PutAsJsonAsync(HoldPath(e.Id, p.Id), new PaymentHoldInput(Guid.CreateVersion7(), e.ClientId));
        Assert.Equal(HttpStatusCode.Conflict, competing.StatusCode);
        Assert.Equal("engagements.proposal_payment_in_progress", await CodeAsync(competing));
        var replacement = await PostAsync(artist, $"/api/v2/engagements/{e.Id}/proposals", new ProposalInput("Outra", 900));
        Assert.Equal(HttpStatusCode.Conflict, replacement.StatusCode);
        Assert.Equal("engagements.proposal_payment_in_progress", await CodeAsync(replacement));
        var closure = await client.PostAsJsonAsync($"/api/v2/engagements/{e.Id}/closure", new { confirmed = true });
        Assert.Equal(HttpStatusCode.Conflict, closure.StatusCode);
        Assert.Equal("engagements.payment_pending", await CodeAsync(closure));
        var current = (await client.GetFromJsonAsync<JsonObject>($"/api/v3/engagements/{e.Id}"))!;
        Assert.Equal("Negotiating", current["state"]!.GetValue<string>());
        Assert.Equal("PaymentPending", current["currentProposal"]!["state"]!.GetValue<string>());

        // Liberação de outra cobrança não tem efeito; a da cobrança reservada devolve a proposta a Pending.
        Assert.Equal(HttpStatusCode.NoContent, (await service.DeleteAsync(HoldPath(e.Id, p.Id) + "/" + Guid.CreateVersion7())).StatusCode);
        Assert.Equal("PaymentPending", (await client.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{e.Id}/proposals/{p.Id}"))!.State);
        Assert.Equal(HttpStatusCode.NoContent, (await service.DeleteAsync(HoldPath(e.Id, p.Id) + "/" + charge)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await service.DeleteAsync(HoldPath(e.Id, p.Id) + "/" + charge)).StatusCode);
        Assert.Equal("Pending", (await client.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{e.Id}/proposals/{p.Id}"))!.State);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(artist, $"/api/v2/engagements/{e.Id}/proposals", new ProposalInput("Outra", 900))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await service.PutAsJsonAsync(HoldPath(e.Id, p.Id), new PaymentHoldInput(charge, e.ClientId))).StatusCode);
    }

    [Fact]
    public async Task Payment_events_complete_or_release_once_and_reject_divergence()
    {
        var (e, p) = await NegotiatingAsync();
        using var service = Service(); using var client = Client();
        var failedCharge = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.OK, (await service.PutAsJsonAsync(HoldPath(e.Id, p.Id), new PaymentHoldInput(failedCharge, e.ClientId))).StatusCode);
        var failed = PaymentAcceptance.Failed(failedCharge, e.Id, p.Id);
        await RecordAsync(failed);
        await RecordAsync(failed);
        Assert.Equal("Pending", (await client.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{e.Id}/proposals/{p.Id}"))!.State);

        var charge = Guid.CreateVersion7();
        var held = (await (await service.PutAsJsonAsync(HoldPath(e.Id, p.Id), new PaymentHoldInput(charge, e.ClientId))).Content.ReadFromJsonAsync<PaymentHoldView>())!;
        // Evento de falha atrasado de outra cobrança não libera a reserva atual.
        await RecordAsync(PaymentAcceptance.Failed(failedCharge, e.Id, p.Id, "canceled"));
        await Assert.ThrowsAsync<InvalidEngagementData>(() => RecordAsync(PaymentAcceptance.Paid(Guid.CreateVersion7(), held, DateTimeOffset.UtcNow)));
        await Assert.ThrowsAsync<InvalidEngagementData>(() => RecordAsync(PaymentAcceptance.Paid(charge, held with { Amount = 700 }, DateTimeOffset.UtcNow)));
        Assert.Equal("PaymentPending", (await client.GetFromJsonAsync<ProposalView>($"/api/v2/engagements/{e.Id}/proposals/{p.Id}"))!.State);

        var paidAt = EngagementRules.Instant(DateTimeOffset.UtcNow.AddMinutes(-1));
        var paid = PaymentAcceptance.Paid(charge, held, paidAt);
        await RecordAsync(paid);
        await RecordAsync(paid);
        await Assert.ThrowsAsync<InvalidEngagementData>(() => RecordAsync(paid with { CorrelationId = "outro" }));
        await RecordAsync(PaymentAcceptance.Paid(charge, held, paidAt.AddMinutes(5)));
        await RecordAsync(PaymentAcceptance.Failed(charge, e.Id, p.Id));
        var result = (await client.GetFromJsonAsync<EngagementView>($"/api/v2/engagements/{e.Id}"))!;
        Assert.Equal("Agreed", result.State); Assert.Equal("Accepted", result.CurrentProposal!.State); Assert.Equal(paidAt, result.CurrentProposal.AcceptedAt);
        Assert.Equal(held.Revision + 1, result.Revision);
        await using var database = fixture.CreateOwnerContext();
        Assert.Equal(5, await database.PaymentInbox.CountAsync(x => x.ChargeId == charge || x.ChargeId == failedCharge));
        Assert.Equal(charge, (await database.Engagements.AsNoTracking().SingleAsync(x => x.Id == e.Id)).PaymentChargeId);
        await Assert.ThrowsAsync<InvalidEngagementData>(() => RecordAsync(paid with { MessageId = Guid.CreateVersion7(), Type = "payments.charge-refunded.v1" }));
    }

    [Fact]
    public async Task Presentation_requires_minimum_amount_and_active_recipient_and_fails_closed()
    {
        var (e, _) = await NegotiatingAsync();
        using var artist = Client("bob");
        var path = $"/api/v2/engagements/{e.Id}/proposals";
        var low = await PostAsync(artist, path, new ProposalInput("Barata", 99.99m));
        Assert.Equal(HttpStatusCode.BadRequest, low.StatusCode);
        Assert.NotNull((await low.Content.ReadFromJsonAsync<JsonObject>())!["errors"]!["amount"]);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(artist, path, new ProposalInput("Mínima", 100m))).StatusCode);

        var key = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(artist, path, new ProposalInput("Repetida", 300), key)).StatusCode);
        fixture.InactiveRecipients.Add(e.ArtistAccountId);
        try
        {
            var blocked = await PostAsync(artist, path, new ProposalInput("Sem recebedor", 300));
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            Assert.Equal("engagements.artist_cannot_receive", await CodeAsync(blocked));
            // Repetição da mesma chave devolve o resultado original sem consultar o Payments.
            Assert.Equal(HttpStatusCode.OK, (await PostAsync(artist, path, new ProposalInput("Repetida", 300), key)).StatusCode);
        }
        finally { fixture.InactiveRecipients.Remove(e.ArtistAccountId); }

        using var host = fixture.NewHost(paymentsUnavailable: true); using var unavailable = host.CreateClient();
        unavailable.DefaultRequestHeaders.Authorization = artist.DefaultRequestHeaders.Authorization;
        var down = await PostAsync(unavailable, path, new ProposalInput("Indisponível", 300));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Equal("engagements.payments_unavailable", await CodeAsync(down));
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(unavailable, path, new ProposalInput("Repetida", 300), key)).StatusCode);
        using var client = Client();
        Assert.Equal(3, (await client.GetFromJsonAsync<Page<ProposalView>>(path))!.Total);
    }
}
