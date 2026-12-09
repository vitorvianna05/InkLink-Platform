using InkLink.Engagements.Application;
using InkLink.Engagements.Application.Negotiations;

namespace InkLink.Engagements.Api.Extensions;

internal static class NegotiationEndpointExtensions
{
    public static IEndpointRouteBuilder MapNegotiations(this IEndpointRouteBuilder endpoints)
    {
        endpoints.Map("/api/v1/engagements/{**remainder}", () => Results.Problem(statusCode: 410,
            title: "Engagements v1 was retired. Use /api/v2/engagements and its paginated proposals resource.",
            extensions: new Dictionary<string, object?> { ["code"] = "engagements.api_version_retired" }))
            .RequireAuthorization(InkLink.Authentication.AccessTokens.UserPolicy);
        var group = endpoints.MapGroup("/api/v2/engagements").WithTags("Engagements");
        group.MapPost("", async (RequestInput input, HttpContext http, ManageEngagements manage, CancellationToken cancellationToken) =>
        {
            var result = await manage.RequestAsync(input, Key(http), cancellationToken);
            return result.Created ? Results.Created($"/api/v2/engagements/{result.Value.Id}", result.Value) : Results.Ok(result.Value);
        }).RequireEngagementsAccount().Produces<EngagementView>(201).Produces<EngagementView>().WithErrors();
        group.MapGet("", (ManageEngagements manage, CancellationToken cancellationToken, string perspective = "client", int limit = 20, string? cursor = null) =>
            manage.ListAsync(perspective, limit, cursor, cancellationToken)).RequireEngagementsAccount().Produces<Page<EngagementView>>().WithErrors();
        group.MapGet("/{id:guid}", (Guid id, ManageEngagements manage, CancellationToken cancellationToken) => manage.ReadAsync(id, cancellationToken))
            .RequireEngagementsAccount().Produces<EngagementView>().WithErrors();
        group.MapPost("/{id:guid}/proposals", async (Guid id, ProposalInput input, HttpContext http, ManageEngagements manage, CancellationToken cancellationToken) =>
        {
            var result = await manage.PresentAsync(id, input, Key(http), cancellationToken);
            return result.Created ? Results.Created($"/api/v2/engagements/{id}/proposals/{result.Value.Id}", result.Value) : Results.Ok(result.Value);
        }).RequireEngagementsAccount().Produces<ProposalView>(201).Produces<ProposalView>().WithErrors();
        group.MapGet("/{id:guid}/proposals", (Guid id, ManageEngagements manage, CancellationToken cancellationToken, int limit = 20, string? cursor = null) =>
            manage.ListProposalsAsync(id, limit, cursor, cancellationToken)).RequireEngagementsAccount().Produces<Page<ProposalView>>().WithErrors();
        group.MapGet("/{id:guid}/proposals/{proposalId:guid}", (Guid id, Guid proposalId, ManageEngagements manage, CancellationToken cancellationToken) =>
            manage.ReadProposalAsync(id, proposalId, cancellationToken)).RequireEngagementsAccount().Produces<ProposalView>().WithErrors();
        // O aceite passa a acontecer com o pagamento no Payments (decisão 0022): a rota direta foi retirada sem coexistência.
        group.MapPut("/{id:guid}/proposals/{proposalId:guid}/acceptance", (Guid id, Guid proposalId) => Results.Problem(statusCode: 410,
            title: "Direct acceptance was retired. Accept and pay the proposal with POST /api/v1/payments/charges.",
            extensions: new Dictionary<string, object?> { ["code"] = "engagements.direct_acceptance_retired" }))
            .RequireEngagementsAccount().ProducesProblem(410).WithErrors();
        var v3 = endpoints.MapGroup("/api/v3/engagements").WithTags("Engagements v3");
        v3.MapPost("", async (RequestInput input, HttpContext http, ManageEngagements manage, CancellationToken ct) =>
        {
            var result = await manage.RequestAsync(input, Key(http), ct);
            var view = EngagementViewV3.From(result.Value);
            return result.Created ? Results.Created($"/api/v3/engagements/{view.Id}", view) : Results.Ok(view);
        }).RequireEngagementsAccount().Produces<EngagementViewV3>(201).Produces<EngagementViewV3>().WithErrors();
        v3.MapGet("", async (ManageEngagements manage, CancellationToken ct, string perspective = "client", int limit = 20, string? cursor = null) =>
        {
            var page = await manage.ListAsync(perspective, limit, cursor, ct);
            return new Page<EngagementViewV3>(page.Items.Select(EngagementViewV3.From).ToArray(), page.NextCursor, page.HasMore, page.Total);
        }).RequireEngagementsAccount().Produces<Page<EngagementViewV3>>().WithErrors();
        v3.MapGet("/{id:guid}", async (Guid id, ManageEngagements manage, CancellationToken ct) =>
            EngagementViewV3.From(await manage.ReadAsync(id, ct))).RequireEngagementsAccount().Produces<EngagementViewV3>().WithErrors();
        return endpoints;
    }

    private static Guid Key(HttpContext context)
    {
        if (!Guid.TryParse(context.Request.Headers["Idempotency-Key"].ToString(), out var key) || key == Guid.Empty)
            throw EngagementsFailure.Invalid("idempotencyKey", "Idempotency-Key must be a nonempty UUID.");
        return key;
    }

    private static RouteHandlerBuilder WithErrors(this RouteHandlerBuilder endpoint) => endpoint.ProducesValidationProblem()
        .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(500).ProducesProblem(503);
}
