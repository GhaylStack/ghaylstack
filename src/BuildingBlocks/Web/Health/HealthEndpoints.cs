using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GhaylStack.Framework.Web.Health;

public static partial class HealthEndpoints
{
    private const string Hidden = "[redacted]";

    [SuppressMessage("Design", "CA1034", Justification = "The nested response type is part of the public health endpoint contract.")]
    public sealed record HealthResult(string Status, IEnumerable<HealthEntry> Results);

    [SuppressMessage("Design", "CA1034", Justification = "The nested response type is part of the public health endpoint contract.")]
    public sealed record HealthEntry(
        string Name,
        string Status,
        string? Description,
        double DurationMs,
        Dictionary<string, object>? Details = default);

    public static IEndpointRouteBuilder MapGhaylHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/health/live", Live)
            .WithName("Liveness")
            .WithTags("Health")
            .AllowAnonymous()
            .DisableRateLimiting()
            .Produces<HealthResult>();

        app.MapGet("/health/ready", ReadyAsync)
            .WithName("Readiness")
            .WithTags("Health")
            .AllowAnonymous()
            .DisableRateLimiting()
            .Produces<HealthResult>()
            .Produces<HealthResult>(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static IResult Live(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Results.Ok(new HealthResult(nameof(HealthStatus.Healthy), []));
    }

    private static async Task<IResult> ReadyAsync(
        [FromServices] HealthCheckService? checks,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (checks is null)
        {
            // Missing readiness infrastructure must leave the independent process probe routable.
            return Results.Json(
                new HealthResult(nameof(HealthStatus.Unhealthy), []),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var report = await checks.CheckHealthAsync(cancellationToken).ConfigureAwait(false);
        var entries = new List<HealthEntry>(report.Entries.Count);
        foreach (var (name, result) in report.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            entries.Add(new HealthEntry(
                SafeText(name),
                result.Status.ToString(),
                Describe(result),
                result.Duration.TotalMilliseconds,
                ProjectDetails(result.Data)));
        }

        int code = report.Status == HealthStatus.Healthy
            ? StatusCodes.Status200OK
            : StatusCodes.Status503ServiceUnavailable;
        return Results.Json(new HealthResult(report.Status.ToString(), entries), statusCode: code);
    }

    private static string? Describe(HealthReportEntry entry)
    {
        string? description = entry.Description;
        if (description is null)
        {
            return null;
        }

        // HealthCheckService may use the raw exception message as its description.
        string? message = entry.Exception?.Message;
        if (!string.IsNullOrEmpty(message) && description.Contains(message, StringComparison.Ordinal))
        {
            return Hidden;
        }

        return SafeText(description);
    }

    private static Dictionary<string, object>? ProjectDetails(IReadOnlyDictionary<string, object> data)
    {
        if (data.Count == 0)
        {
            return null;
        }

        var details = new Dictionary<string, object>(data.Count, StringComparer.Ordinal);
        foreach (var (key, value) in data)
        {
            if (UnsafeText(key))
            {
                continue;
            }

            // Public probes must never walk provider objects or serialize an exception graph.
            details[key] = value switch
            {
                null => "null",
                _ when Confidential(key) => Hidden,
                string text => SafeText(text),
                bool or byte or sbyte or short or ushort or int or uint or long or ulong or decimal => value,
                float single when float.IsFinite(single) => single,
                double number when double.IsFinite(number) => number,
                DateTime or DateTimeOffset or TimeSpan => value,
                _ => Hidden
            };
        }

        return details;
    }

    private static string SafeText(string value) => UnsafeText(value) || Confidential(value) ? Hidden : value;

    private static bool UnsafeText(string value) =>
        value.Length > 512 || value.Contains("://", StringComparison.Ordinal) ||
        value.Any(static c => char.IsControl(c) || c is '=' or ';' or '@' or '\\' or '\u2028' or '\u2029');

    private static readonly string[] SensitiveTerms =
    [
        "password", "passphrase", "secret", "token", "apikey", "accesskey", "credential",
        "privatekey", "connectionstring", "bearer", "authorization", "stacktrace", "cookie"
    ];

    private static bool Confidential(string value)
    {
        string compact = string.Concat(value.Where(char.IsLetterOrDigit));
        return SensitiveTerms.Any(term => compact.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
            compact.Equals("pwd", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("SG.", StringComparison.OrdinalIgnoreCase);
    }
}
