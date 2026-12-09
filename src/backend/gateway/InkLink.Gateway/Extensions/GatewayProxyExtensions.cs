using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

namespace InkLink.Gateway.Extensions;

internal static class GatewayProxyExtensions
{
    public static IServiceCollection AddBackendProxy(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var routes = new List<RouteConfig>();
        var clusters = new List<ClusterConfig>();
        routes.AddIdentityRoutes();
        routes.AddCatalogRoutes();
        clusters.AddBackendCluster("identity", configuration["Gateway:IdentityAddress"], environment);
        clusters.AddBackendCluster("catalog", configuration["Gateway:CatalogAddress"], environment);
        if (!string.IsNullOrWhiteSpace(configuration["Gateway:EngagementsAddress"]))
        {
            routes.Add(new RouteConfig { RouteId = "engagements", ClusterId = "engagements", Match = new RouteMatch { Path = "/api/v1/engagements/{**remainder}" }, AuthorizationPolicy = "default" });
            routes.Add(new RouteConfig { RouteId = "engagements-v2", ClusterId = "engagements", Match = new RouteMatch { Path = "/api/v2/engagements/{**remainder}" }, AuthorizationPolicy = "default" });
            routes.Add(new RouteConfig { RouteId = "engagements-v3", ClusterId = "engagements", Match = new RouteMatch { Path = "/api/v3/engagements/{**remainder}" }, AuthorizationPolicy = "default" });
            clusters.AddBackendCluster("engagements", configuration["Gateway:EngagementsAddress"], environment);
        }
        if (!string.IsNullOrWhiteSpace(configuration["Gateway:MessagingAddress"]))
        {
            routes.Add(new RouteConfig { RouteId = "conversations", ClusterId = "messaging", Match = new RouteMatch { Path = "/api/v1/conversations/{**remainder}" }, AuthorizationPolicy = "default" });
            clusters.AddBackendCluster("messaging", configuration["Gateway:MessagingAddress"], environment);
        }
        if (!string.IsNullOrWhiteSpace(configuration["Gateway:SchedulingAddress"]))
        {
            routes.Add(new RouteConfig { RouteId = "scheduling", ClusterId = "scheduling", Match = new RouteMatch { Path = "/api/v1/scheduling/{**remainder}" }, AuthorizationPolicy = "default" });
            clusters.AddBackendCluster("scheduling", configuration["Gateway:SchedulingAddress"], environment);
        }
        if (!string.IsNullOrWhiteSpace(configuration["Gateway:FinanceAddress"]))
        {
            routes.Add(new RouteConfig { RouteId = "finance", ClusterId = "finance", Match = new RouteMatch { Path = "/api/v1/finance/{**remainder}" }, AuthorizationPolicy = "default" });
            clusters.AddBackendCluster("finance", configuration["Gateway:FinanceAddress"], environment);
        }
        if (!string.IsNullOrWhiteSpace(configuration["Gateway:PaymentsAddress"]))
        {
            // Notificações do provedor (decisão 0022) chegam sem token do InkLink; o Payments verifica a autenticidade,
            // limita o corpo e reconsulta o provedor antes de aplicar qualquer mudança.
            routes.Add(new RouteConfig { RouteId = "payments-notifications", ClusterId = "payments", Order = 0, Match = new RouteMatch { Path = "/api/v1/payments/notifications/{provider}", Methods = ["POST"] }, AuthorizationPolicy = "anonymous" });
            routes.Add(new RouteConfig { RouteId = "payments", ClusterId = "payments", Order = 1, Match = new RouteMatch { Path = "/api/v1/payments/{**remainder}" }, AuthorizationPolicy = "default" });
            clusters.AddBackendCluster("payments", configuration["Gateway:PaymentsAddress"], environment);
        }
        services.AddReverseProxy().LoadFromMemory(routes, clusters)
            .AddTransforms(context =>
            {
                context.AddRequestHeaderRemove("Cookie");
                context.AddRequestHeaderRemove("X-User-Id");
                context.AddRequestHeaderRemove("X-Roles");
            });
        return services;
    }
}
