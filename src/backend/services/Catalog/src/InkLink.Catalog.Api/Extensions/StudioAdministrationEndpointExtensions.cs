using InkLink.Catalog.Application.Studios;

namespace InkLink.Catalog.Api.Extensions;

internal static class StudioAdministrationEndpointExtensions
{
    public static IEndpointRouteBuilder MapStudioAdministration(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v2/admin/studios").WithTags("Studio administration");
        group.MapGet("", (ManageStudios command, CancellationToken ct) => command.ListAsync(ct))
            .RequireCatalogAccount().Produces<IReadOnlyList<StudioDetails>>().WithAdminErrors();
        group.MapPost("", async (StudioInput input, ManageStudios command, CancellationToken ct) =>
        {
            var studio = await command.CreateAsync(input, ct);
            return Results.Created($"/api/v2/admin/studios/{studio.Id}", studio);
        }).RequireCatalogAccount().Produces<StudioDetails>(201).WithAdminErrors();
        group.MapPut("/{studioId:guid}", (Guid studioId, StudioInput input, ManageStudios command, CancellationToken ct) => command.RenameAsync(studioId, input, ct))
            .RequireCatalogAccount().Produces<StudioDetails>().WithAdminErrors();
        group.MapPut("/{studioId:guid}/artists/{artistId:guid}", async (Guid studioId, Guid artistId, ManageStudios command, CancellationToken ct) =>
        {
            await command.AssociateAsync(studioId, artistId, ct);
            return Results.NoContent();
        }).RequireCatalogAccount().Produces(204).WithAdminErrors();
        group.MapDelete("/{studioId:guid}/artists/{artistId:guid}", async (Guid studioId, Guid artistId, ManageStudios command, CancellationToken ct) =>
        {
            await command.DisassociateAsync(studioId, artistId, ct);
            return Results.NoContent();
        }).RequireCatalogAccount().Produces(204).WithAdminErrors();
        return endpoints;
    }

    private static RouteHandlerBuilder WithAdminErrors(this RouteHandlerBuilder endpoint) =>
        endpoint.ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesValidationProblem().ProducesProblem(500).ProducesProblem(503);
}
