using Microsoft.AspNetCore.OpenApi;

namespace InkLink.Catalog.Api.Extensions;

internal static class CatalogDocumentationExtensions
{
    public static IServiceCollection AddCatalogDocumentation(this IServiceCollection services)
    {
        static void Configure(OpenApiOptions options)
        {
            options.AddSchemaTransformer<ProblemDetailsSchemaTransformer>();
            options.AddSchemaTransformer<CatalogInputSchemaTransformer>();
            options.AddOperationTransformer<AuthenticationOpenApi>();
        }
        services.AddOpenApi(Configure);
        services.AddOpenApi("v2", Configure);
        return services;
    }

    public static WebApplication MapCatalogDocumentation(this WebApplication app)
    {
        if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing")) app.MapOpenApi();
        return app;
    }
}
