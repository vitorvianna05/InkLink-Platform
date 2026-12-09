using System.Diagnostics;
using System.Text.Json.Serialization;
using InkLink.Authentication;
using InkLink.Payments.Application.Accounts;
using InkLink.Payments.Application.Charges;
using InkLink.Payments.Application.Notifications;
using InkLink.Payments.Application.Reconciliation;
using InkLink.Payments.Application.Recipients;
using InkLink.Payments.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

namespace InkLink.Payments.Api.Extensions;

internal static class PaymentsHostExtensions
{
    public static IServiceCollection AddPaymentsUseCases(this IServiceCollection services, IConfiguration configuration)
    {
        var fee = configuration.GetValue("Payments:FeeBasisPoints", 1000);
        var minimum = configuration.GetValue("Payments:MinimumAmountCents", 10_000L);
        var maximum = configuration.GetValue("Payments:MaximumAmountCents", Money.MaximumCents);
        services.AddSingleton(PaymentsSettings.Validate(fee, minimum, maximum));
        services.AddScoped<ResolvePaymentsAccount>();
        services.AddScoped<ManageRecipient>();
        services.AddScoped<ObserveCharge>();
        services.AddScoped<ManageCharges>();
        services.AddScoped<ReceiveNotification>();
        services.AddScoped<ProcessNotifications>();
        services.AddScoped<ReconcileCharges>();
        return services;
    }

    public static IServiceCollection AddPaymentsAuthentication(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddInkLinkAccessTokens(configuration, environment);
        services.AddScoped<PaymentsCaller>();
        services.AddScoped<ICurrentPaymentsAccount>(provider => provider.GetRequiredService<PaymentsCaller>());
        return services;
    }

    public static WebApplication UsePaymentsAuthentication(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<PaymentsCallerMiddleware>();
        return app;
    }

    public static RouteHandlerBuilder RequirePaymentsAccount(this RouteHandlerBuilder endpoint) =>
        endpoint.RequireAuthorization(AccessTokens.UserPolicy).WithMetadata(new PaymentsAccountEndpoint());

    public static IServiceCollection AddPaymentsHttpContracts(this IServiceCollection services)
    {
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow);
        services.AddSingleton<IProblemDetailsWriter, ApiProblemDetailsWriter>();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            context.ProblemDetails.Extensions["traceId"] = Activity.Current?.TraceId.ToString() ?? context.HttpContext.TraceIdentifier;
            context.ProblemDetails.Extensions.TryAdd("code", "http." + context.ProblemDetails.Status);
        });
        services.AddExceptionHandler<PaymentsExceptionHandler>();
        return services;
    }

    public static WebApplication UsePaymentsHttpErrors(this WebApplication app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        return app;
    }

    public static IServiceCollection AddPaymentsDocumentation(this IServiceCollection services) => services.AddOpenApi(options =>
    {
        options.AddSchemaTransformer<ProblemDetailsSchemaTransformer>();
        options.AddOperationTransformer<AuthenticationOpenApi>();
        options.AddOperationTransformer<IdempotencyOpenApi>();
    });

    public static WebApplication MapPaymentsDocumentation(this WebApplication app)
    {
        if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")) app.MapOpenApi();
        return app;
    }

    public static IEndpointRouteBuilder MapPaymentsHealth(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health/live", () => TypedResults.Ok(new HealthResponse("Healthy")))
            .WithSummary("Check process liveness")
            .WithDescription("Returns 200 while the process responds; does not query the database.")
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        app.MapGet("/health/ready", async (HealthCheckService health, CancellationToken cancellationToken) =>
        {
            var report = await health.CheckHealthAsync(check => check.Tags.Contains("ready"), cancellationToken);
            return report.Status == HealthStatus.Healthy
                ? Results.Ok(new HealthResponse("Healthy"))
                : Results.Problem(statusCode: 503, title: "Service unavailable", extensions: new Dictionary<string, object?> { ["code"] = "payments.database_unavailable" });
        })
            .WithSummary("Check Payments readiness")
            .WithDescription("Returns 200 when the payments schema is readable, or 503 with code payments.database_unavailable.")
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        return app;
    }
}

internal sealed class AuthenticationOpenApi : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<Microsoft.AspNetCore.Authorization.IAuthorizeData>().Any()) return Task.CompletedTask;
        var document = context.Document ?? throw new InvalidOperationException("OpenAPI document is required.");
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Keycloak access token for inklink-api from an approved user client, or a technical client on internal routes. Identity confirms local roles."
        };
        operation.Security ??= [];
        operation.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", document)] = [] });
        return Task.CompletedTask;
    }
}

internal sealed class IdempotencyOpenApi : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var path = context.Description.RelativePath ?? string.Empty;
        if (context.Description.HttpMethod != "POST" || path.Contains("notifications", StringComparison.Ordinal)
            || path.Contains("simulator", StringComparison.Ordinal) || path.EndsWith("verification-link", StringComparison.Ordinal)
            || path.EndsWith("cancellation", StringComparison.Ordinal)) return Task.CompletedTask;
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = "Idempotency-Key",
            In = ParameterLocation.Header,
            Required = true,
            Description = "Nonempty UUID. Same key and normalized payload repeat the result; a different payload returns 409.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uuid" }
        });
        return Task.CompletedTask;
    }
}
