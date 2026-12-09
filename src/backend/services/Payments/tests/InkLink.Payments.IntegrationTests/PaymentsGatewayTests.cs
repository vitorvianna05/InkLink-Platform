using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using InkLink.Payments.Infrastructure.Providers.Simulated;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Yarp.ReverseProxy.Forwarder;

namespace InkLink.Payments.IntegrationTests;

[Collection("payments")]
public sealed class PaymentsGatewayTests(PaymentsFixture fixture)
{
    [Fact]
    public async Task Gateway_routes_payments_keeps_notifications_anonymous_and_hides_internal_routes()
    {
        using var gateway = fixture.Base.Gateway().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Gateway:PaymentsAddress", "http://payments.test/");
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IForwarderHttpClientFactory>(new GatewayClients(fixture));
                services.AddHttpClient<InkLink.Gateway.Documentation.GatewayDocuments>().ConfigurePrimaryHttpMessageHandler(() => new GatewayRouter(fixture));
            });
        });
        using var client = gateway.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/payments/configuration")).StatusCode);

        // A notificação passa pelo Gateway sem token e é rejeitada pelo Payments sem assinatura válida.
        var forged = new StringContent("""{"EventId":"evt_gateway","ExternalId":"sim_ch_x","Kind":"charge"}""", System.Text.Encoding.UTF8, "application/json");
        forged.Headers.Add(SimulatedProvider.SignatureHeader, new string('0', 64));
        var rejected = await client.PostAsync("/api/v1/payments/notifications/simulated", forged);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        Assert.Equal("payments.notification_rejected", (await rejected.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>());
        // Só o POST de notificação é anônimo; outras rotas do Payments exigem token no Gateway.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/payments/notifications/simulated")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Base.Token("alice"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/payments/configuration")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/internal/recipients/{fixture.Base.Accounts["bob"]}/status")).StatusCode);
        var document = (await client.GetFromJsonAsync<JsonObject>("/swagger/documents/payments.json"))!;
        Assert.NotNull(document["paths"]!["/api/v1/payments/charges"]);
        Assert.Null(document["paths"]!["/api/v1/internal/recipients/{artistAccountId}/status"]);
        Assert.Equal("/", document["servers"]![0]!["url"]!.GetValue<string>());
    }

    private sealed class GatewayClients(PaymentsFixture fixture) : IForwarderHttpClientFactory
    {
        public HttpMessageInvoker CreateClient(ForwarderHttpClientContext context) => new(new GatewayRouter(fixture));
    }

    private sealed class GatewayRouter(PaymentsFixture fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var invoker = new HttpMessageInvoker(request.RequestUri!.Host == "payments.test" ? fixture.Host.Server.CreateHandler() : fixture.Base.Identity.Server.CreateHandler());
            return await invoker.SendAsync(request, ct);
        }
    }
}
