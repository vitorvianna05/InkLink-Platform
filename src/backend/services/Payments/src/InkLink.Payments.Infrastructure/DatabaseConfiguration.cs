using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Notifications;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace InkLink.Payments.Infrastructure;

public sealed class PaymentsDatabaseOptions
{
    public const string Section = "PaymentsDatabase";
    public string ConnectionString { get; set; } = string.Empty;
}

public sealed class DatabaseOptionsValidator : IValidateOptions<PaymentsDatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, PaymentsDatabaseOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
            return ValidateOptionsResult.Fail("PaymentsDatabase:ConnectionString is required. Configure environment variables or user secrets.");
        try
        {
            var connection = new NpgsqlConnectionStringBuilder(options.ConnectionString);
            if (string.IsNullOrWhiteSpace(connection.Host) || string.IsNullOrWhiteSpace(connection.Database)
                || string.IsNullOrWhiteSpace(connection.Username) || string.IsNullOrWhiteSpace(connection.Password))
                return ValidateOptionsResult.Fail("Payments database configuration requires host, database, username and password.");
            return ValidateOptionsResult.Success;
        }
        catch (ArgumentException)
        {
            return ValidateOptionsResult.Fail("Payments database configuration is invalid.");
        }
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddPaymentsInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<PaymentsDatabaseOptions>, DatabaseOptionsValidator>();
        services.AddOptions<PaymentsDatabaseOptions>().Bind(configuration.GetSection(PaymentsDatabaseOptions.Section)).ValidateOnStart();
        services.AddDbContext<PaymentsDbContext>((provider, options) => Configure(options,
            provider.GetRequiredService<IOptions<PaymentsDatabaseOptions>>().Value.ConnectionString));
        services.AddScoped<IChargeStore, EfChargeStore>();
        services.AddScoped<IRecipientStore, EfRecipientStore>();
        services.AddScoped<INotificationInbox, EfNotificationInbox>();
        services.AddHealthChecks().AddCheck<PaymentsReadinessCheck>("payments-database", tags: ["ready"]);
        services.TryAddClock();
        return services;
    }

    private static void TryAddClock(this IServiceCollection services)
    {
        if (services.All(service => service.ServiceType != typeof(TimeProvider))) services.AddSingleton(TimeProvider.System);
    }

    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString, postgres => postgres.MigrationsHistoryTable("__ef_migrations_history", "payments"));
}

public sealed class PaymentsDbContextFactory : IDesignTimeDbContextFactory<PaymentsDbContext>
{
    public PaymentsDbContext CreateDbContext(string[] args)
    {
        var configuration = new PaymentsDatabaseOptions
        {
            ConnectionString = Environment.GetEnvironmentVariable("PaymentsDatabase__ConnectionString") ?? string.Empty
        };
        var result = new DatabaseOptionsValidator().Validate(null, configuration);
        if (result.Failed) throw new InvalidOperationException(string.Join(" ", result.Failures));
        var options = new DbContextOptionsBuilder<PaymentsDbContext>();
        DependencyInjection.Configure(options, configuration.ConnectionString);
        return new PaymentsDbContext(options.Options);
    }
}

internal sealed class PaymentsReadinessCheck(PaymentsDbContext database) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await database.Charges.Take(1).ToListAsync(cancellationToken);
            await database.Recipients.Take(1).ToListAsync(cancellationToken);
            await database.Notifications.Take(1).ToListAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            return HealthCheckResult.Unhealthy("Payments database unavailable or schema not migrated.");
        }
    }
}
