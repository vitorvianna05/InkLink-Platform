using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using InkLink.Engagements.Application.Payments;
using InkLink.Engagements.Domain;
using InkLink.Engagements.Infrastructure.Integration;
using RabbitMQ.Client;

namespace InkLink.Engagements.Api.Extensions;

/// <summary>Integração com o Payments (P15): situação do recebedor, reserva da proposta e eventos da cobrança.</summary>
internal static class PaymentsExtensions
{
    private const string HoldPolicy = "engagements-payment-hold-writer";

    public static IServiceCollection AddPaymentsIntegration(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var address = configuration["Engagements:PaymentsAddress"];
        var authority = configuration["Authentication:Authority"];
        if (!Uri.TryCreate(address, UriKind.Absolute, out var payments) || payments.Scheme is not ("http" or "https")
            || (payments.Scheme != "https" && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            || payments.UserInfo.Length != 0 || payments.Query.Length != 0 || payments.Fragment.Length != 0 || !Uri.TryCreate(authority, UriKind.Absolute, out var issuer))
            throw new InvalidOperationException("Engagements requires the Payments address; HTTPS is mandatory outside local/test environments.");
        var secret = configuration["Engagements:ClientSecret"];
        if (string.IsNullOrWhiteSpace(secret)) throw new InvalidOperationException("Engagements:ClientSecret is required from secure configuration.");
        services.AddSingleton(new PaymentsCredentials(new Uri(issuer, issuer.AbsolutePath.TrimEnd('/') + "/protocol/openid-connect/token"), "inklink-engagements", secret));
        services.AddHttpClient<IPaymentsDirectory, PaymentsDirectory>(http => { http.BaseAddress = payments; http.Timeout = TimeSpan.FromSeconds(10); })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        services.AddScoped<ManagePaymentHold>();
        services.AddScoped<RecordPayment>();
        services.AddAuthorization(options => options.AddPolicy(HoldPolicy, policy => policy.RequireAuthenticatedUser().RequireAssertion(c =>
            c.User.FindFirstValue("inklink_actor") == "service" && c.User.FindFirstValue("azp") == "inklink-payments"
            && (c.User.FindFirstValue("scope") ?? "").Split(' ').Contains("engagements.payment-hold.write", StringComparer.Ordinal))));
        if ((!environment.IsEnvironment("Testing") || configuration.GetValue<bool>("Broker:EnablePaymentConsumer"))
            && !string.IsNullOrWhiteSpace(configuration["Broker:PaymentConsumerUri"]))
            services.AddHostedService<PaymentConsumer>();
        return services;
    }

    public static IEndpointRouteBuilder MapPaymentHold(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/internal/engagements/{engagementId:guid}/proposals/{proposalId:guid}/payment-hold").WithTags("Internal");
        group.MapPut("", (Guid engagementId, Guid proposalId, PaymentHoldInput input, ManagePaymentHold hold, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return hold.HoldAsync(engagementId, proposalId, input, ct);
        }).RequireAuthorization(HoldPolicy).Produces<PaymentHoldView>().ProducesValidationProblem().ProducesProblem(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(500).ProducesProblem(503).WithSummary("Hold the current proposal for a payment charge");
        group.MapDelete("/{chargeId:guid}", async (Guid engagementId, Guid proposalId, Guid chargeId, ManagePaymentHold hold, CancellationToken ct) =>
        {
            await hold.ReleaseAsync(engagementId, proposalId, chargeId, ct);
            return Results.NoContent();
        }).RequireAuthorization(HoldPolicy).Produces(204).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(500).ProducesProblem(503)
            .WithSummary("Release the proposal held by a failed charge");
        return endpoints;
    }
}

internal static class PaymentTelemetry
{
    public const string Name = "InkLink.Engagements.Payments";
    public static readonly ActivitySource Activities = new(Name);
    private static readonly Meter Meter = new(Name);
    private static readonly Counter<long> Deliveries = Meter.CreateCounter<long>("inklink.engagements.payments.deliveries");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("inklink.engagements.payments.processing.duration", "s");
    public static void Record(string outcome, long started)
    {
        var tags = new TagList { { "outcome", outcome } };
        Deliveries.Add(1, tags);
        Duration.Record(Stopwatch.GetElapsedTime(started).TotalSeconds, tags);
    }
}

/// <summary>Consome inklink.engagements.payments.v1 com nova tentativa e fila de inválidos, como o consumidor de reservas.</summary>
internal sealed class PaymentConsumer(IServiceScopeFactory scopes, IConfiguration configuration, IHostEnvironment environment, ILogger<PaymentConsumer> logger) : BackgroundService
{
    private const int MaxAttempts = 10;
    private const string AttemptHeader = "inklink-processing-attempt";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { while (await ConsumeOneAsync(stoppingToken)) { } }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) { logger.LogWarning("Payment consumer cycle failed: {FailureType}", exception.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<bool> ConsumeOneAsync(CancellationToken ct)
    {
        var broker = new Uri(configuration["Broker:PaymentConsumerUri"] ?? throw new InvalidOperationException("Broker URI missing."));
        if (broker.Scheme != "amqps" && !(broker.Scheme == "amqp" && (environment.IsDevelopment() || environment.IsEnvironment("Testing"))))
            throw new InvalidOperationException("Broker requires TLS outside local/test environments.");
        var factory = new ConnectionFactory { Uri = broker, RequestedConnectionTimeout = TimeSpan.FromSeconds(5), AutomaticRecoveryEnabled = false };
        using var connection = factory.CreateConnection("inklink-engagements-payment-consumer");
        using var channel = connection.CreateModel();
        var delivery = channel.BasicGet("inklink.engagements.payments.v1", autoAck: false);
        if (delivery is null) return false;
        var started = Stopwatch.GetTimestamp();
        var attempt = 1;
        PaymentEnvelope? envelope = null;
        Activity? activity = null;
        var outcome = "transport_failure";
        try
        {
            if (delivery.Body.Length > 65536) throw new InvalidEngagementData("event", "Envelope too large.");
            envelope = JsonSerializer.Deserialize<PaymentEnvelope>(delivery.Body.Span, Json) ?? throw new InvalidEngagementData("event", "Envelope required.");
            attempt = ReadAttempt(delivery.BasicProperties);
            var parent = Header(delivery.BasicProperties, "traceparent") ?? envelope.TraceParent;
            ActivityContext.TryParse(parent, null, isRemote: true, out var context);
            activity = PaymentTelemetry.Activities.StartActivity("payment.record", ActivityKind.Consumer, context);
            activity?.SetTag("messaging.message.id", envelope.MessageId.ToString());
            activity?.SetTag("messaging.operation.attempt", attempt);
            activity?.SetTag("inklink.correlation_id", envelope.CorrelationId);
            using var logScope = logger.BeginScope(new Dictionary<string, object?>
            {
                ["eventId"] = envelope.MessageId,
                ["correlationId"] = envelope.CorrelationId,
                ["traceId"] = activity?.TraceId.ToString(),
                ["attempt"] = attempt
            });
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<RecordPayment>().ExecuteAsync(envelope, ct);
            channel.BasicAck(delivery.DeliveryTag, multiple: false);
            outcome = "processed";
            activity?.SetStatus(ActivityStatusCode.Ok);
            logger.LogInformation("Payment event {Type} for engagement {EngagementId} processed", envelope.Type, envelope.Data.EngagementId);
        }
        catch (Exception exception) when (exception is JsonException or InvalidEngagementData)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            channel.BasicReject(delivery.DeliveryTag, requeue: false);
            outcome = "invalid";
            logger.LogWarning("Invalid payment event {EventId} rejected: {FailureType}", envelope?.MessageId, exception.GetType().Name);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.GetType().Name);
            if (attempt >= MaxAttempts)
            {
                channel.BasicReject(delivery.DeliveryTag, requeue: false);
                outcome = "quarantined";
            }
            else
            {
                // Confirma a cópia persistente antes de confirmar a original; em falha de transporte a original volta à fila.
                var properties = channel.CreateBasicProperties();
                properties.Persistent = true;
                properties.ContentType = delivery.BasicProperties.ContentType;
                properties.MessageId = delivery.BasicProperties.MessageId;
                properties.Headers = delivery.BasicProperties.Headers is { } headers ? new Dictionary<string, object>(headers) : new();
                properties.Headers[AttemptHeader] = attempt + 1;
                properties.Headers["inklink-last-failure"] = exception.GetType().Name;
                if (activity?.Id is { } traceParent) properties.Headers["traceparent"] = traceParent;
                var returned = false;
                channel.BasicReturn += (_, _) => returned = true;
                channel.ConfirmSelect();
                channel.BasicPublish("inklink.engagements.payments.retry.v1", "retry", true, properties, delivery.Body);
                channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
                if (returned) throw new InvalidOperationException("Retry event was unroutable.");
                channel.BasicAck(delivery.DeliveryTag, multiple: false);
                outcome = "retry";
            }
            logger.LogWarning("Payment event {EventId} with correlation {CorrelationId} attempt {Attempt}: {Outcome}; {FailureType}",
                envelope?.MessageId, envelope?.CorrelationId, attempt, outcome, exception.GetType().Name);
        }
        finally
        {
            PaymentTelemetry.Record(outcome, started);
            activity?.Dispose();
        }
        return true;
    }

    private static int ReadAttempt(IBasicProperties properties)
    {
        if (properties.Headers is null || !properties.Headers.TryGetValue(AttemptHeader, out var value)) return 1;
        if (value is int number && number is >= 1 and <= MaxAttempts) return number;
        throw new InvalidEngagementData("attempt", "Invalid processing attempt.");
    }

    private static string? Header(IBasicProperties properties, string name) =>
        properties.Headers is { } headers && headers.TryGetValue(name, out var value)
            ? value is byte[] bytes ? Encoding.UTF8.GetString(bytes) : value as string
            : null;
}
