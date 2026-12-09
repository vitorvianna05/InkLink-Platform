using System.Security.Claims;
using InkLink.Payments.Application;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Notifications;
using InkLink.Payments.Application.Providers;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;
using InkLink.Payments.Infrastructure.Providers.Simulated;
using Microsoft.AspNetCore.Mvc;

namespace InkLink.Payments.Api.Extensions;

public sealed record SimulatedOutcomeInput(string? Outcome);

internal static class PaymentsEndpointExtensions
{
    public const string RecipientStatusPolicy = "payments-recipient-status-reader";
    private const int NotificationBodyLimit = 64 * 1024;

    public static IServiceCollection AddPaymentsInternalPolicies(this IServiceCollection services)
    {
        services.AddAuthorization(options => options.AddPolicy(RecipientStatusPolicy, policy => policy.RequireAuthenticatedUser().RequireAssertion(c =>
            c.User.FindFirstValue("inklink_actor") == "service" && c.User.FindFirstValue("azp") == "inklink-engagements"
            && (c.User.FindFirstValue("scope") ?? "").Split(' ').Contains("payments.recipient-status.read", StringComparer.Ordinal))));
        return services;
    }

    public static IEndpointRouteBuilder MapPayments(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/payments").WithTags("Payments");

        group.MapGet("/configuration", (ManageCharges charges) => charges.Configuration())
            .RequirePaymentsAccount().Produces<PaymentsConfigurationView>().WithErrors()
            .WithSummary("Read payment channel configuration").WithDescription("Limits, fee and the card tokenization module with the provider public key.");

        group.MapGet("/recipients/me", (ManageRecipient recipients, CancellationToken ct) => recipients.ReadMineAsync(ct))
            .RequirePaymentsAccount().Produces<RecipientView>().WithErrors().WithSummary("Read the artist payout account");
        group.MapPost("/recipients/me", async (RecipientInput input, ManageRecipient recipients, HttpContext http, CancellationToken ct) =>
        {
            var result = await recipients.RegisterAsync(input, Key(http), ct);
            return result.Created ? Results.Created("/api/v1/payments/recipients/me", result.Value) : Results.Ok(result.Value);
        }).RequirePaymentsAccount().Produces<RecipientView>(201).Produces<RecipientView>().WithErrors().WithSummary("Register the artist payout account");
        group.MapPost("/recipients/me/verification-link", (ManageRecipient recipients, CancellationToken ct) => recipients.CreateVerificationLinkAsync(ct))
            .RequirePaymentsAccount().Produces<VerificationLinkView>().WithErrors().WithSummary("Create a new identity verification link");

        group.MapPost("/charges", async (ChargeInput input, ManageCharges charges, HttpContext http, CancellationToken ct) =>
        {
            var result = await charges.CreateAsync(input, Key(http), ct);
            return result.Created ? Results.Created($"/api/v1/payments/charges/{result.Value.Id}", result.Value) : Results.Ok(result.Value);
        }).RequirePaymentsAccount().Produces<ChargeView>(201).Produces<ChargeView>().WithErrors()
            .WithSummary("Accept and pay the current proposal").WithDescription("Holds the proposal in Engagements, splits the amount and creates the charge.");
        group.MapGet("/charges", (Guid engagementId, ManageCharges charges, CancellationToken ct, int limit = 20, string? cursor = null) =>
            charges.ListAsync(engagementId, limit, cursor, ct)).RequirePaymentsAccount().Produces<Page<ChargeView>>().WithErrors().WithSummary("List charges of an engagement");
        group.MapGet("/charges/{chargeId:guid}", (Guid chargeId, ManageCharges charges, CancellationToken ct) => charges.ReadAsync(chargeId, ct))
            .RequirePaymentsAccount().Produces<ChargeView>().WithErrors().WithSummary("Read a charge");
        group.MapPost("/charges/{chargeId:guid}/cancellation", (Guid chargeId, ManageCharges charges, CancellationToken ct) => charges.CancelAsync(chargeId, ct))
            .RequirePaymentsAccount().Produces<ChargeView>().WithErrors().WithSummary("Cancel a pending charge to change the payment method");

        group.MapPost("/notifications/{provider}", async (string provider, HttpContext http, ReceiveNotification receive, CancellationToken ct) =>
        {
            if (http.Request.ContentLength > NotificationBodyLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var reader = new StreamReader(http.Request.Body);
            var buffer = new char[NotificationBodyLimit + 1];
            var read = await reader.ReadBlockAsync(buffer, ct);
            if (read > NotificationBodyLimit) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            var headers = http.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            await receive.ExecuteAsync(provider, new NotificationRequest(headers, new string(buffer, 0, read)), ct);
            return Results.Ok();
        }).AllowAnonymous().Produces(200).ProducesProblem(401).ProducesProblem(404).ProducesProblem(413).ProducesProblem(500)
            .WithSummary("Receive a payment provider notification").WithDescription("Authenticity check and idempotent Inbox; the state is always read again from the provider.");

        app.MapGet("/api/v1/internal/recipients/{artistAccountId:guid}/status", (Guid artistAccountId, ManageRecipient recipients, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return recipients.ReadStatusAsync(artistAccountId, ct);
        }).RequireAuthorization(RecipientStatusPolicy).Produces<RecipientStatusView>().ProducesProblem(401).ProducesProblem(403).ProducesProblem(500).ProducesProblem(503)
            .WithTags("Internal").WithSummary("Read whether an artist can receive payments");

        var providers = app.Services.GetRequiredService<IPaymentProviders>();
        if ((app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")) && providers.Current is SimulatedProvider)
            group.MapPost("/simulator/charges/{chargeId:guid}/outcome", SimulateAsync).RequirePaymentsAccount().Produces(204).WithErrors()
                .WithSummary("Simulate the bank outcome of a pending charge").WithDescription("Development and Testing only. Goes through the notification Inbox.");
        return app;
    }

    private static async Task<IResult> SimulateAsync(Guid chargeId, SimulatedOutcomeInput input, ICurrentPaymentsAccount current, IChargeStore charges,
        IPaymentProviders providers, ReceiveNotification receive, CancellationToken ct)
    {
        var account = current.Account ?? throw new PaymentsFailure(PaymentsError.Unauthenticated, "authentication.required");
        var outcome = input.Outcome switch { "paid" => ChargeStatus.Paid, "expired" => ChargeStatus.Expired, _ => (ChargeStatus?)null }
            ?? throw PaymentsFailure.Invalid("outcome", "Use paid or expired.");
        var charge = await charges.FindAsync(chargeId, ct);
        if (charge is null || charge.ClientId != account.Id || charge.Provider != SimulatedProvider.ProviderName) throw PaymentsFailure.NotFound();
        if (charge.Status != ChargeStatus.Pending || charge.ExternalId is null) throw PaymentsFailure.Conflict("payments.charge_not_pending");
        var simulator = (SimulatedProvider)providers.Get(SimulatedProvider.ProviderName);
        await receive.ExecuteAsync(simulator.RouteName, simulator.Settle(charge.ExternalId, outcome), ct);
        return Results.NoContent();
    }

    private static Guid Key(HttpContext context)
    {
        if (!Guid.TryParse(context.Request.Headers["Idempotency-Key"].ToString(), out var key) || key == Guid.Empty)
            throw PaymentsFailure.Invalid("idempotencyKey", "Idempotency-Key must be a nonempty UUID.");
        return key;
    }

    private static RouteHandlerBuilder WithErrors(this RouteHandlerBuilder endpoint) => endpoint.ProducesValidationProblem()
        .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(500).ProducesProblem(503);
}
