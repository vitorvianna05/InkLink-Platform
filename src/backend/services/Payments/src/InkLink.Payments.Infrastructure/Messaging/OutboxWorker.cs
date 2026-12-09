using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using InkLink.Payments.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace InkLink.Payments.Infrastructure.Messaging;

public static class PaymentsTelemetry
{
    public const string Name = "InkLink.Payments";
    public const string Exchange = "inklink.payments.events.v1";
    public static readonly ActivitySource Activities = new(Name);
    private static readonly Meter Meter = new(Name);
    private static readonly Counter<long> Publications = Meter.CreateCounter<long>("inklink.payments.publications");
    private static readonly Histogram<double> Age = Meter.CreateHistogram<double>("inklink.payments.outbox.age", "s");
    public static readonly Counter<long> Cycles = Meter.CreateCounter<long>("inklink.payments.worker.cycles");

    public static Activity? StartPublish(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var parent = document.RootElement.TryGetProperty("traceParent", out var trace) ? trace.GetString() : null;
        ActivityContext.TryParse(parent, null, out var context);
        return Activities.StartActivity("payment.publish", ActivityKind.Producer, context);
    }

    public static void Record(string outcome, DateTimeOffset created)
    {
        var tags = new TagList { { "outcome", outcome } };
        Publications.Add(1, tags);
        Age.Record(Math.Max(0, (DateTimeOffset.UtcNow - created).TotalSeconds), tags);
    }
}

/// <summary>Publica a Outbox no exchange direto durável inklink.payments.events.v1 com confirmação do broker.</summary>
public sealed class OutboxWorker(IServiceScopeFactory scopes, IConfiguration configuration, IHostEnvironment environment, ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                while (await PublishOneAsync(scope.ServiceProvider.GetRequiredService<PaymentsDbContext>(), stoppingToken)) { }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning("Payments outbox cycle failed: {FailureType}", exception.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<bool> PublishOneAsync(PaymentsDbContext database, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var pending = await new OutboxQueue(database).LockNextAsync(cancellationToken);
        if (pending is null) { await transaction.CommitAsync(cancellationToken); return false; }
        using var activity = PaymentsTelemetry.StartPublish(pending.Payload);
        activity?.SetTag("messaging.message.id", pending.Id.ToString());
        try
        {
            var broker = new Uri(configuration["Broker:Uri"] ?? throw new InvalidOperationException("Broker URI missing."));
            if (broker.Scheme != "amqps" && !(broker.Scheme == "amqp" && (environment.IsDevelopment() || environment.IsEnvironment("Testing"))))
                throw new InvalidOperationException("Broker requires TLS outside local/test environments.");
            var factory = new ConnectionFactory { Uri = broker, RequestedConnectionTimeout = TimeSpan.FromSeconds(5), AutomaticRecoveryEnabled = false };
            using var connection = factory.CreateConnection("inklink-payments-outbox");
            using var channel = connection.CreateModel();
            channel.ConfirmSelect();
            var properties = channel.CreateBasicProperties();
            properties.Persistent = true;
            properties.ContentType = "application/json";
            properties.MessageId = pending.Id.ToString();
            if (activity?.Id is { } traceParent) properties.Headers = new Dictionary<string, object> { ["traceparent"] = traceParent };
            var returned = false;
            channel.BasicReturn += (_, _) => returned = true;
            channel.BasicPublish(PaymentsTelemetry.Exchange, pending.RoutingKey, mandatory: true, properties, Encoding.UTF8.GetBytes(pending.Payload));
            channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
            if (returned) throw new InvalidOperationException("Broker returned an unroutable event.");
            activity?.SetStatus(ActivityStatusCode.Ok);
            pending.PublishedAt = DateTimeOffset.UtcNow;
            pending.LastError = null;
            pending.NextAttemptAt = null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            pending.RecordFailure(exception.GetType().Name, DateTimeOffset.UtcNow);
            logger.LogWarning("Payments outbox publish failed for {EventId}: {FailureType}; attempts {Attempts}; quarantined {Quarantined}",
                pending.Id, pending.LastError, pending.Attempts, pending.QuarantinedAt.HasValue);
        }
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        database.ChangeTracker.Clear();
        PaymentsTelemetry.Record(pending.PublishedAt.HasValue ? "published" : pending.QuarantinedAt.HasValue ? "quarantined" : "retry", pending.CreatedAt);
        return pending.PublishedAt.HasValue;
    }
}
