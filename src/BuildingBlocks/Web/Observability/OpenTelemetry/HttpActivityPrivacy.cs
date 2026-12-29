using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OpenTelemetry;

namespace GhaylStack.Framework.Web.Observability.OpenTelemetry;

internal sealed class HttpActivityPrivacy : BaseProcessor<Activity>
{
    private const string Hidden = "[redacted]";
    private const string UnknownRoute = "[unmatched]";

    internal static void ServerRequest(Activity span, HttpRequest request)
    {
        var endpoint = request.HttpContext.GetEndpoint() as RouteEndpoint;
        var route = endpoint?.RoutePattern.RawText ?? UnknownRoute;
        var host = endpoint?.Metadata.GetMetadata<IHostMetadata>()?.Hosts;
        var name = host is [var only] && !only.Contains('*') ? only : Hidden;
        SetRequest(span, request.Method, request.Scheme, name, route);
    }

    internal static void ServerResponse(Activity span, HttpResponse response)
    {
        // Routing may not have run at the time the request event was raised.
        ServerRequest(span, response.HttpContext.Request);
        SetStatus(span, response.StatusCode);
    }

    internal static void ClientRequest(Activity span, HttpRequestMessage request) =>
        SetRequest(span, request.Method.Method, request.RequestUri is { IsAbsoluteUri: true } uri ? uri.Scheme : null,
            Hidden, Hidden);

    internal static void ClientResponse(Activity span, HttpResponseMessage response)
    {
        if (response.RequestMessage is { } request)
        {
            ClientRequest(span, request);
        }

        SetStatus(span, (int)response.StatusCode);
    }

    public override void OnEnd(Activity span)
    {
        if (span.Source.Name is not ("Microsoft.AspNetCore" or "System.Net.Http")
            && span.GetCustomProperty("Ghayl.Http.Route") is null)
        {
            return;
        }

        // Framework diagnostics can append tags after enrichment. Enforce the boundary again
        // before processors that export the finished HTTP activity.
        var method = (span.GetTagItem("http.method") ?? span.GetTagItem("http.request.method")) as string;
        var scheme = (span.GetTagItem("http.scheme") ?? span.GetTagItem("url.scheme")) as string;
        var status = span.GetTagItem("http.status_code") ?? span.GetTagItem("http.response.status_code");
        var target = span.GetCustomProperty("Ghayl.Http.Route") as string ?? Hidden;
        var host = span.GetCustomProperty("Ghayl.Http.Host") as string ?? Hidden;
        SetRequest(span, method, scheme, host, target);
        if (status is int code)
        {
            SetStatus(span, code);
        }
    }

    private static void SetRequest(Activity span, string? method, string? scheme, string host, string target)
    {
        foreach (var tag in span.TagObjects.Where(static tag => IsHttpDetail(tag.Key)).ToArray())
        {
            span.SetTag(tag.Key, null);
        }

        method = method is "GET" or "HEAD" or "POST" or "PUT" or "DELETE" or "PATCH" or "OPTIONS" or "TRACE" or "CONNECT"
            ? method
            : "OTHER";
        scheme = scheme is "https" or "http" ? scheme : Hidden;
        span.SetCustomProperty("Ghayl.Http.Route", target);
        span.SetCustomProperty("Ghayl.Http.Host", host);
        span.DisplayName = target == Hidden ? method : $"{method} {target}";
        span.SetTag("http.method", method);
        span.SetTag("http.request.method", method);
        span.SetTag("http.scheme", scheme);
        span.SetTag("url.scheme", scheme);
        span.SetTag("http.host", host);
        span.SetTag("http.target", target);
        if (target != Hidden && target != UnknownRoute)
        {
            span.SetTag("http.route", target);
        }

        if (span.StatusDescription is not null)
        {
            span.SetStatus(span.Status);
        }
    }

    private static bool IsHttpDetail(string name) =>
        name.StartsWith("http.", StringComparison.Ordinal)
        || name.StartsWith("url.", StringComparison.Ordinal)
        || name.StartsWith("net.", StringComparison.Ordinal)
        || name.StartsWith("network.", StringComparison.Ordinal)
        || name.StartsWith("server.", StringComparison.Ordinal)
        || name.StartsWith("client.", StringComparison.Ordinal)
        || name is "user_agent.original" or "exception.message" or "exception.stacktrace";

    private static void SetStatus(Activity span, int code)
    {
        span.SetTag("http.status_code", code);
        span.SetTag("http.response.status_code", code);
    }
}
