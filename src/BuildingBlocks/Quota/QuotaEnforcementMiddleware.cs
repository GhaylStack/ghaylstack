using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Quota;

public sealed class QuotaEnforcementMiddleware : IMiddleware
{
    private static readonly Action<ILogger, QuotaResource, long, long, Exception?> LogRejection =
        LoggerMessage.Define<QuotaResource, long, long>(
            LogLevel.Warning,
            new EventId(1502, "Rejected"),
            "Quota refused for {Resource} at usage {CurrentUsage} with limit {Limit}.");

    private readonly ApiCallAccounting _accounting;
    private readonly ILogger<QuotaEnforcementMiddleware> _logger;
    private readonly TimeProvider _timeProvider;

    public QuotaEnforcementMiddleware(
        IQuotaService quotaService,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
        QuotaOptions options,
        ILogger<QuotaEnforcementMiddleware> logger,
        TimeProvider timeProvider)
    {
        _accounting = new ApiCallAccounting(quotaService, tenantAccessor, options);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        if (_accounting.GetChargeableTenantId(context) is { } tenantId)
        {
            var decision = await _accounting.ChargeAsync(tenantId, context.RequestAborted).ConfigureAwait(false);
            if (!decision.Allowed)
            {
                await RejectAsync(context, decision).ConfigureAwait(false);
                return;
            }
        }

        await next(context).ConfigureAwait(false);
    }

    private Task RejectAsync(HttpContext context, QuotaCheckResult decision)
    {
        context.Items[HttpContextItemKeys.QuotaRejected] = true;
        LogRejection(_logger, decision.Resource, decision.CurrentUsage, decision.Limit, null);

        var response = context.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        response.Headers.Remove("Retry-After");

        var request = context.Request;
        var correlationIds = request.Headers["X-Correlation-ID"];
        var correlationId = correlationIds.Count > 0 ? correlationIds[0] : null;
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status429TooManyRequests,
            Title = "Quota Exceeded",
            Type = "https://datatracker.ietf.org/doc/html/rfc6585#section-4",
            Instance = request.Path.Value,
            Detail = string.Create(CultureInfo.InvariantCulture,
                $"Monthly quota for {decision.Resource} exceeded ({decision.CurrentUsage}/{decision.Limit})."),
            Extensions =
            {
                ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier,
                ["correlationId"] = correlationId ?? context.TraceIdentifier,
                ["resource"] = decision.Resource.ToString(),
                ["currentUsage"] = decision.CurrentUsage,
                ["limit"] = decision.Limit
            }
        };

        if (decision.ResetAtUtc is { } reset)
        {
            problem.Extensions["resetAtUtc"] = reset.ToString("O", CultureInfo.InvariantCulture);
            long ticks = (reset - _timeProvider.GetUtcNow()).Ticks;
            if (ticks > 0)
            {
                // Round up without losing a partial second on long intervals.
                long seconds = 1 + (ticks - 1) / TimeSpan.TicksPerSecond;
                response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            }
        }

        return response.WriteAsJsonAsync(
            problem,
            options: JsonSerializerOptions.Web,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }

    private readonly struct ApiCallAccounting
    {
        private const long UnitsPerRequest = 1L;
        private static readonly PathString[] ExemptPaths =
            ["/health", "/healthz", "/ready", "/live", "/alive", "/metrics"];

        private readonly IQuotaService _quotaService;
        private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
        private readonly QuotaOptions _options;

        public ApiCallAccounting(
            IQuotaService quotaService,
            IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
            QuotaOptions options)
        {
            ArgumentNullException.ThrowIfNull(quotaService);
            ArgumentNullException.ThrowIfNull(tenantAccessor);
            ArgumentNullException.ThrowIfNull(options);

            _quotaService = quotaService;
            _tenantAccessor = tenantAccessor;
            _options = options;
        }

        public string? GetChargeableTenantId(HttpContext context)
        {
            if (!_options.Enabled || IsExempt(context.Request.Path))
            {
                return null;
            }

            var id = _tenantAccessor.MultiTenantContext?.TenantInfo?.Id;
            return string.IsNullOrWhiteSpace(id) ? null : id;
        }

        public ValueTask<QuotaCheckResult> ChargeAsync(string tenantId, CancellationToken requestAborted) =>
            _quotaService.CheckAndRecordAsync(tenantId, QuotaResource.ApiCalls, UnitsPerRequest, requestAborted);

        private static bool IsExempt(PathString path) =>
            ExemptPaths.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
