using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Framework.Web.Operations;

/// <summary>Attach explicit OpenAPI declarations in addition to the handler's inferred response metadata.</summary>
public static class OperationMetadata
{
    public static RouteHandlerBuilder DescribeOperation(this RouteHandlerBuilder route,
        string operationId, string summary, string? description = null)
    {
        route.WithName(operationId).WithSummary(summary);
        return description is null ? route : route.WithDescription(description);
    }

    public static RouteHandlerBuilder Reports<T>(this RouteHandlerBuilder route,
        int success, params ReadOnlySpan<int> otherStatuses) =>
        route.Produces<T>(success).Reports(otherStatuses);

    public static RouteHandlerBuilder Reports(this RouteHandlerBuilder route, params ReadOnlySpan<int> statuses)
    {
        foreach (var status in statuses)
        {
            route.Produces(status);
        }

        return route;
    }
}
