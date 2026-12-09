using System.Net;
using System.Net.Http.Json;
using InkLink.Engagements.IntegrationTests;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Charges;
using InkLink.Payments.Infrastructure.Integration;
using InkLink.Payments.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace InkLink.Payments.IntegrationTests;

public sealed class MutableClock : TimeProvider
{
    private DateTimeOffset? now;
    public void Set(DateTimeOffset value) => now = value.ToUniversalTime();
    public void Advance(TimeSpan value) => now = GetUtcNow() + value;
    public void Reset() => now = null;
    public override DateTimeOffset GetUtcNow() => now ?? DateTimeOffset.UtcNow;
}

public sealed class PaymentsFixture : IAsyncLifetime
{
    public const string Secret = "fixture-payments-secret";
    public EngagementFixture Base { get; } = new();
    public MutableClock Clock { get; } = new();
    public string OwnerConnection { get; private set; } = "";
    public string AppConnection { get; private set; } = "";
    public PaymentsHost Host { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Base.InitializeAsync();
        var connection = await Base.DatabaseAsync("payments"); OwnerConnection = connection.Owner; AppConnection = connection.App;
        await using (var db = CreateOwnerContext()) { await db.Database.MigrateAsync(); await db.Database.MigrateAsync(); }
        Host = new(this);
    }

    public PaymentsDbContext CreateOwnerContext()
    {
        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        Infrastructure.DependencyInjection.Configure(options, OwnerConnection);
        return new(options.Options);
    }

    public HttpClient Client(string? user = "alice", PaymentsHost? host = null)
    {
        var http = (host ?? Host).CreateClient();
        if (user is not null) http.DefaultRequestHeaders.Authorization = new("Bearer", Base.Token(user));
        return http;
    }

    public async Task DisposeAsync() { Host?.Dispose(); await Base.DisposeAsync(); }
}

[CollectionDefinition("payments")]
public sealed class PaymentsCollection : ICollectionFixture<PaymentsFixture>;

public sealed class PaymentsHost(PaymentsFixture fixture, bool engagementsUnavailable = false) : WebApplicationFactory<PaymentsProgram>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        foreach (var setting in new Dictionary<string, string?>
        {
            ["PaymentsDatabase:ConnectionString"] = fixture.AppConnection,
            ["Authentication:Authority"] = fixture.Base.Authority,
            ["Authentication:Audience"] = "inklink-api",
            ["Authentication:UserClients:0"] = fixture.Base.UserClient,
            ["Payments:IdentityAddress"] = "http://identity.test/",
            ["Payments:EngagementsAddress"] = "http://engagements.test/",
            ["Payments:ClientSecret"] = PaymentsFixture.Secret,
            ["Payments:Provider"] = "Simulated"
        }) builder.UseSetting(setting.Key, setting.Value);
        builder.ConfigureTestServices(services =>
        {
            services.Configure<JwtBearerOptions>("Bearer", fixture.Base.ValidateTokens);
            services.AddHttpClient<IIdentityDirectory, IdentityDirectory>().ConfigurePrimaryHttpMessageHandler(() => fixture.Base.Identity.Server.CreateHandler());
            services.AddHttpClient<ServiceTokenClient>().ConfigurePrimaryHttpMessageHandler(() => new PaymentsTokenHandler(fixture));
            services.AddHttpClient<IEngagementsDirectory, EngagementsDirectory>().ConfigurePrimaryHttpMessageHandler(() =>
                engagementsUnavailable ? new UnavailableHandler() : fixture.Base.Engagements.Server.CreateHandler());
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(fixture.Clock);
        });
    }
}

internal sealed class PaymentsTokenHandler(PaymentsFixture fixture) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var form = await request.Content!.ReadAsStringAsync(cancellationToken);
        Assert.Contains("client_id=inklink-payments", form); Assert.Contains("client_secret=" + PaymentsFixture.Secret, form);
        Assert.Contains("scope=engagements.payment-hold.write", form); Assert.Contains("grant_type=client_credentials", form);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { access_token = fixture.Base.Token("payments-service", "service", "inklink-payments", "engagements.payment-hold.write") })
        };
    }
}

internal sealed class UnavailableHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
}
