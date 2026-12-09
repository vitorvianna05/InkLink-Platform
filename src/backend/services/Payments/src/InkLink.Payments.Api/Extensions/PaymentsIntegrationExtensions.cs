using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Infrastructure.Integration;
using InkLink.Payments.Infrastructure.Messaging;
using InkLink.Payments.Infrastructure.Providers;
using InkLink.Payments.Infrastructure.Providers.PagarMe;
using InkLink.Payments.Infrastructure.Providers.Simulated;
using InkLink.Payments.Infrastructure.Workers;

namespace InkLink.Payments.Api.Extensions;

internal static class PaymentsIntegrationExtensions
{
    public static IServiceCollection AddPaymentsIntegrations(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var identity = Address(configuration["Payments:IdentityAddress"], environment);
        var engagements = Address(configuration["Payments:EngagementsAddress"], environment);
        var authority = Address(configuration["Authentication:Authority"], environment);
        var secret = configuration["Payments:ClientSecret"];
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Payments:ClientSecret is required from secure configuration.");
        services.AddHttpClient<IIdentityDirectory, IdentityDirectory>(http => { http.BaseAddress = identity; http.Timeout = TimeSpan.FromSeconds(10); })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddSingleton(new EngagementsCredentials(new Uri(authority, authority.AbsolutePath.TrimEnd('/') + "/protocol/openid-connect/token"), "inklink-payments", secret));
        services.AddHttpClient<ServiceTokenClient>(http => http.Timeout = TimeSpan.FromSeconds(10))
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddHttpClient<IEngagementsDirectory, EngagementsDirectory>(http => { http.BaseAddress = engagements; http.Timeout = TimeSpan.FromSeconds(10); })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }

    /// <summary>
    /// O simulador só existe em Development e Testing. Fora deles, Payments:Provider precisa ser um adaptador real configurado.
    /// Adaptadores de provedores anteriores continuam registrados enquanto houver cobranças ou recebedores neles (decisão 0022).
    /// </summary>
    public static IServiceCollection AddPaymentProviders(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var local = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        var current = configuration["Payments:Provider"] ?? (local ? SimulatedProvider.ProviderName : string.Empty);
        if (current == SimulatedProvider.ProviderName && !local)
            throw new InvalidOperationException("The simulated payment provider is restricted to Development and Testing.");
        if (local)
        {
            services.AddSingleton<SimulatedProvider>();
            services.AddSingleton<IPaymentProvider>(provider => provider.GetRequiredService<SimulatedProvider>());
        }
        var pagarMe = configuration.GetSection(PagarMeOptions.Section).Get<PagarMeOptions>();
        if (current == PagarMeProvider.ProviderName || !string.IsNullOrEmpty(pagarMe?.SecretKey))
        {
            pagarMe ??= new PagarMeOptions();
            pagarMe.Validate();
            services.AddSingleton(pagarMe);
            services.AddHttpClient<PagarMeProvider>(http => { http.BaseAddress = pagarMe.BaseAddress; http.Timeout = TimeSpan.FromSeconds(20); })
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddSingleton<IPaymentProvider>(provider => provider.GetRequiredService<PagarMeProvider>());
        }
        services.AddSingleton<IPaymentProviders>(provider => new PaymentProviders(provider.GetServices<IPaymentProvider>(), current));
        return services;
    }

    public static IServiceCollection AddPaymentsWorkers(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddSingleton(new PaymentsWorkerOptions(
            TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Payments:NotificationIntervalSeconds", 2), 1, 60)),
            TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Payments:ReconciliationIntervalSeconds", 300), 5, 3600))));
        if (!environment.IsEnvironment("Testing") || configuration.GetValue<bool>("Broker:EnableWorkers")) services.AddHostedService<OutboxWorker>();
        if (!environment.IsEnvironment("Testing") || configuration.GetValue<bool>("Payments:EnableWorkers")) services.AddHostedService<PaymentsWorker>();
        return services;
    }

    private static Uri Address(string? value, IHostEnvironment environment)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || (uri.Scheme != "https" && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("Payments requires a valid backend address; HTTPS is mandatory outside local/test environments.");
        return uri;
    }
}
