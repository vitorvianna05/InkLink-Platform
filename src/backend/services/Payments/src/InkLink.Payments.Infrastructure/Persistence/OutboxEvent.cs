using System.Diagnostics;
using System.Text.Json;
using InkLink.Payments.Application.Charges;
using Microsoft.EntityFrameworkCore;

namespace InkLink.Payments.Infrastructure.Persistence;

public sealed class OutboxEvent
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Guid Id { get; set; }
    public Guid ChargeId { get; set; }
    public string Type { get; set; } = string.Empty;
    public string RoutingKey { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public DateTimeOffset? QuarantinedAt { get; set; }

    public void RecordFailure(string error, DateTimeOffset now)
    {
        Attempts++;
        LastError = error.Length <= 200 ? error : error[..200];
        if (Attempts >= 10) { QuarantinedAt = now; NextAttemptAt = null; return; }
        NextAttemptAt = now.AddSeconds(Math.Min(300, 2 * Math.Pow(2, Attempts - 1)));
    }

    /// <summary>Envelope v1 da decisão 0010.</summary>
    public static OutboxEvent From(PaymentEvent change)
    {
        var id = Guid.CreateVersion7();
        var payload = new
        {
            messageId = id,
            type = change.Type,
            schemaVersion = 1,
            occurredAt = change.OccurredAt,
            correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N"),
            causationId = (string?)null,
            traceParent = Activity.Current?.Id,
            data = change.Data
        };
        return new OutboxEvent
        {
            Id = id,
            ChargeId = change.ChargeId,
            Type = change.Type,
            RoutingKey = change.RoutingKey,
            Payload = JsonSerializer.Serialize(payload, Json),
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}

public sealed class OutboxQueue(PaymentsDbContext database)
{
    // O chamador mantém a transação até gravar o resultado da publicação.
    public Task<OutboxEvent?> LockNextAsync(CancellationToken cancellationToken) => database.Outbox.FromSqlRaw(
        "SELECT * FROM payments.outbox WHERE \"PublishedAt\" IS NULL AND \"QuarantinedAt\" IS NULL AND (\"NextAttemptAt\" IS NULL OR \"NextAttemptAt\" <= now()) ORDER BY \"CreatedAt\", \"Id\" LIMIT 1 FOR UPDATE SKIP LOCKED")
        .SingleOrDefaultAsync(cancellationToken);
}
