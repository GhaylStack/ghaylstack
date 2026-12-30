using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace GhaylStack.Framework.Quota;

public sealed class QuotaEnforcementMiddleware : IMiddleware
{
    private static readonly PathString[] ExemptPaths = ["/health", "/healthz", "/ready", "/live", "/alive", "/metrics"];
    private static readonly Action<ILogger, QuotaResource, long, long, Exception?> Rejected =
        LoggerMessage.Define<QuotaResource, long, long>(
            LogLevel.Warning, new EventId(1502, nameof(Rejected)),
            "Quota refused for {Resource} at usage {CurrentUsage} with limit {Limit}.");

    private readonly IQuotaService _quotaService;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
    private readonly QuotaOptions _options;
    private readonly ILogger<QuotaEnforcementMiddleware> _logger;
    private readonly TimeProvider _clock;

    public QuotaEnforcementMiddleware(
        IQuotaService quotaService,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
        QuotaOptions options,
        ILogger<QuotaEnforcementMiddleware> logger,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(quotaService);
        ArgumentNullException.ThrowIfNull(tenantAccessor);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _quotaService = quotaService;
        _tenantAccessor = tenantAccessor;
        _options = options;
        _logger = logger;
        _clock = timeProvider;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (_options.Enabled && !IsExempt(context.Request.Path))
        {
            var tenantId = _tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
            if (!string.IsNullOrWhiteSpace(tenantId))
            {
                var result = await _quotaService.CheckAndRecordAsync(
                    tenantId, QuotaResource.ApiCalls, 1, context.RequestAborted).ConfigureAwait(false);
                if (!result.Allowed)
                {
                    await RejectAsync(context, result).ConfigureAwait(false);
                    return;
                }
            }
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsExempt(PathString path)
    {
        foreach (var prefix in ExemptPaths.AsSpan())
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private Task RejectAsync(HttpContext context, QuotaCheckResult result)
    {
        context.Items[HttpContextItemKeys.QuotaRejected] = true;
        Rejected(_logger, result.Resource, result.CurrentUsage, result.Limit, null);

        const int status = StatusCodes.Status429TooManyRequests;
        var problem = new ProblemDetails
        {
            Status = status,
            Title = "Quota Exceeded",
            Type = "https://datatracker.ietf.org/doc/html/rfc6585#section-4",
            Instance = context.Request.Path.Value,
            Detail = string.Create(CultureInfo.InvariantCulture,
                $"Monthly quota for {result.Resource} exceeded ({result.CurrentUsage}/{result.Limit})."),
            Extensions =
            {
                ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier,
                ["correlationId"] = context.Request.Headers["X-Correlation-ID"].FirstOrDefault() ?? context.TraceIdentifier,
                ["resource"] = result.Resource.ToString(),
                ["currentUsage"] = result.CurrentUsage,
                ["limit"] = result.Limit
            }
        };

        var response = context.Response;
        response.StatusCode = status;
        response.Headers.Remove(HeaderNames.RetryAfter);
        if (result.ResetAtUtc is { } reset)
        {
            problem.Extensions["resetAtUtc"] = reset.ToString("O", CultureInfo.InvariantCulture);
            long ticks = (reset - _clock.GetUtcNow()).Ticks;
            if (ticks > 0)
            {
                long seconds = 1 + ((ticks - 1) / TimeSpan.TicksPerSecond);
                response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            }
        }

        return response.WriteAsJsonAsync(
            problem, JsonSerializerOptions.Web, "application/problem+json", context.RequestAborted);
    }
}
