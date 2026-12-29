using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Serilog.Core;
using Serilog.Events;

namespace GhaylStack.Framework.Web.Observability.Logging.Serilog;

public class HttpRequestContextEnricher(IHttpContextAccessor httpContextAccessor) : ILogEventEnricher
{
    private static readonly HashSet<string> SensitiveFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "User", "UserId", "Tenant", "TenantId", "UserEmail", "UserName", "Email", "UserAgent",
        "Authorization", "RequestHeaders", "Query", "QueryString", "RequestQuery", "RequestBody",
        "Actor", "ActorId", "Target", "TargetId", "Caller", "CallerId", "Jti", "Token", "Reason",
        "AccessToken", "RawTarget", "RequestId", "ConnectionId", "SessionId", "RemoteIpAddress"
    };

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        ArgumentNullException.ThrowIfNull(propertyFactory);
        var http = httpContextAccessor.HttpContext;
        if (http is null)
        {
            return;
        }

        // Scope properties can carry identities even when the log template is constant.
        // The protected audit record is handled separately from operational logging.
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var discardScope = IsGrantRequest(route)
            || IsGrantRequest(http.Request.Path.Value)
            || http.Request.Headers.ContainsKey(MultitenancyConstants.Identifier)
            || (logEvent.Properties.TryGetValue("SourceContext", out var source)
                && source is ScalarValue { Value: string category }
                && category.Contains("ImpersonationGrant", StringComparison.OrdinalIgnoreCase));

        var fields = logEvent.Properties.Keys;
        var removed = discardScope ? fields : fields.Where(SensitiveFields.Contains);
        foreach (var key in removed.ToArray())
        {
            logEvent.RemovePropertyIfPresent(key);
        }

        var method = http.Request.Method switch
        {
            "GET" or "HEAD" or "POST" or "PUT" or "DELETE" or "PATCH" or "OPTIONS" => http.Request.Method,
            _ => "OTHER"
        };

        // Only server-declared route templates are safe. Paths can contain credentials or IDs.
        logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty("RequestMethod", method));
        logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty("RequestPath", route ?? "[unmatched]"));
    }

    private static bool IsGrantRequest(string? path) =>
        path?.Contains("impersonation/grants", StringComparison.OrdinalIgnoreCase) == true;
}
