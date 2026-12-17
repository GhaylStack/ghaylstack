using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace GhaylStack.Modules.Identity.Authorization.Jwt;

public class ConfigureJwtBearerOptions : IConfigureNamedOptions<JwtBearerOptions>
{
    private readonly JwtOptions _options;
    private readonly IHostEnvironment _environment;

    public ConfigureJwtBearerOptions(IOptions<JwtOptions> options, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        _options = options.Value;
        _environment = environment;
    }

    public void Configure(JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        Configure(string.Empty, options);
    }

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (name != JwtBearerDefaults.AuthenticationScheme)
        {
            return;
        }

        byte[] key = Encoding.ASCII.GetBytes(_options.SigningKey);

        options.RequireHttpsMetadata = true;
        options.SaveToken = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(key),
            ValidIssuer = _options.Issuer,
            ValidateIssuer = true,
            ValidateLifetime = true,
            ValidAudience = _options.Audience,
            ValidateAudience = true,
            RoleClaimType = ClaimTypes.Role,
            ClockSkew = TimeSpan.FromMinutes(2)
        };
        // Capture the validation failure reason so OnChallenge can include it (in Development).
        // Without this we get a body of `{"error":"Unauthorized"}` with no clue why JwtBearer rejected.
        const string FailureKey = "JwtAuthFailure";
        bool isDev = _environment.IsDevelopment();

        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = context =>
            {
                // Stash the exception type+message on HttpContext so OnChallenge can surface it.
                context.HttpContext.Items[FailureKey] =
                    $"{context.Exception.GetType().Name}: {context.Exception.Message}";

                // Server-side log so we can also see the rejection reason in the API console.
                var failedLogger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("Ghayl.Identity.JwtAuth");
                failedLogger.LogWarning(context.Exception,
                    "JwtBearer authentication FAILED for {Method} {Path}: {Reason}",
                    SanitizeForLog(context.HttpContext.Request.Method),
                    SanitizeForLog(context.HttpContext.Request.Path.ToString()),
                    context.Exception.Message);
                return Task.CompletedTask;
            },
            OnChallenge = context =>
            {
                context.HandleResponse();
                if (!context.Response.HasStarted)
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.ContentType = "application/problem+json";

                    // Was an Authorization header even sent? Helps distinguish "JWT rejected"
                    // from "no token at all" — both produce 401 but for very different reasons.
                    bool hadAuthHeader = !string.IsNullOrEmpty(context.HttpContext.Request.Headers.Authorization);

                    // Resolved per request: UseRequestLocalization runs ahead of UseAuthorization,
                    // which is where this challenge is emitted, so the negotiated UI culture is already
                    // in place and this 401 reads in the same language as every other error.
                    var localizer = context.HttpContext.RequestServices
                        .GetRequiredService<IStringLocalizer<SharedResources>>();

                    // RFC 9457 ProblemDetails — matches the contract the rest of the API uses
                    // for error responses (via the global exception handler).
                    var problem = new ProblemDetails
                    {
                        Type = "https://datatracker.ietf.org/doc/html/rfc7235#section-3.1",
                        Title = localizer["Error.Unauthorized"],
                        Status = StatusCodes.Status401Unauthorized,
                        Detail = localizer["Error.AuthenticationRequired"],
                        Instance = context.HttpContext.Request.Path,
                    };

                    // In Development surface the actual JwtBearer rejection reason; in Production keep the
                    // body opaque to avoid leaking validation internals.
                    if (isDev)
                    {
                        if (context.HttpContext.Items[FailureKey] is string reason)
                        {
                            problem.Extensions["reason"] = reason;
                        }
                        else if (!hadAuthHeader)
                        {
                            problem.Extensions["reason"] = "No Authorization header on the request.";
                        }
                        else
                        {
                            // Header present but JwtBearer didn't fire OnAuthenticationFailed —
                            // typically means the bearer scheme didn't match the AuthorizationPolicy.
                            problem.Extensions["reason"] = "Bearer token present but JwtBearer did not validate it (scheme mismatch?).";
                        }

                        var challengeLogger = context.HttpContext.RequestServices
                            .GetRequiredService<ILoggerFactory>()
                            .CreateLogger("Ghayl.Identity.JwtAuth");
                        challengeLogger.LogWarning(
                            "JwtBearer challenge for {Method} {Path}: hadAuthHeader={HadHeader} reason={Reason}",
                            SanitizeForLog(context.HttpContext.Request.Method),
                            SanitizeForLog(context.HttpContext.Request.Path.ToString()),
                            hadAuthHeader,
                            problem.Extensions["reason"]);
                    }

                    var traceId = context.HttpContext.TraceIdentifier;
                    if (!string.IsNullOrEmpty(traceId))
                    {
                        problem.Extensions["traceId"] = traceId;
                    }

                    var result = System.Text.Json.JsonSerializer.Serialize(problem);
                    return context.Response.WriteAsync(result);
                }
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                if (!await SessionAccess.IsAllowedAsync(context.Principal, context.HttpContext.RequestServices,
                    context.HttpContext.RequestAborted).ConfigureAwait(false))
                {
                    context.HttpContext.Items[FailureKey] = "Inactive session or impersonation grant";
                    context.Fail("Inactive session or impersonation grant");
                }
            },
            OnForbidden = _ => throw new ForbiddenException(),
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (string.IsNullOrEmpty(accessToken))
                {
                    return Task.CompletedTask;
                }

                var path = context.HttpContext.Request.Path;
                // Browser EventSource/SignalR can't send an Authorization header, so they use
                // ?access_token=. The narrow path allow-list keeps query-string tokens from leaking elsewhere.
                if (path.StartsWithSegments("/notifications", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWithSegments("/api/v1/realtime/hub", StringComparison.OrdinalIgnoreCase))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    }

    // Strip control chars so attacker-controlled request data can't forge log lines
    // (CodeQL cs/log-injection); defence in depth on top of Kestrel's URI validation.
    private static string SanitizeForLog(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var buffer = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            buffer.Append(char.IsControl(c) ? '_' : c);
        }
        return buffer.ToString();
    }
}
internal static class SessionAccess
{
    internal static async Task<bool> IsAllowedAsync(ClaimsPrincipal? principal, IServiceProvider services, CancellationToken ct)
    {
        if (principal is null) return false;
        string failureType;
        var bindings = principal.FindAll(ClaimConstants.SessionId).ToArray();
        try
        {
            if (!string.IsNullOrEmpty(principal.FindFirstValue(ClaimConstants.ActorSubject)))
            {
                var jti = principal.FindFirstValue(JwtRegisteredClaimNames.Jti);
                if (bindings.Length != 0 || string.IsNullOrEmpty(jti)) return false;

                // Grant storage is global. Do not cache a pre-tenant DbContext in the request scope.
                await using var scope = services.CreateAsyncScope();
                var grants = scope.ServiceProvider.GetRequiredService<IImpersonationGrantService>();
                return !await grants.IsRevokedOrEndedAsync(jti, ct).ConfigureAwait(false);
            }

            // Previously issued ordinary JWTs have no binding and expire on their original schedule.
            if (bindings.Length == 0) return true;
            var tenant = principal.FindFirstValue(ClaimConstants.Tenant);
            var subject = principal.FindFirstValue(ClaimTypes.NameIdentifier);
            return bindings.Length == 1 && Guid.TryParseExact(bindings[0].Value, "D", out var id)
                && id != Guid.Empty && !string.IsNullOrWhiteSpace(tenant) && !string.IsNullOrWhiteSpace(subject)
                && await BoundSession.IsActiveAsync(services, tenant, subject, id, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Fail closed without forwarding database or connection details to development challenges.
            failureType = ex.GetType().Name;
        }
        services.GetRequiredService<ILoggerFactory>().CreateLogger("Ghayl.Identity.JwtAuth")
            .LogWarning("Session validation unavailable ({FailureType})", failureType);
        return false;
    }
}

// A connected SignalR client keeps its original principal. Recheck before each
// client invocation. Passive recipients are not proactively removed by this filter.
internal sealed class SessionHubFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        var caller = invocationContext.Context;
        if (!await SessionAccess.IsAllowedAsync(caller.User, invocationContext.ServiceProvider,
            caller.ConnectionAborted).ConfigureAwait(false))
        {
            caller.Abort();
            throw new HubException("Session is no longer active.");
        }

        return await next(invocationContext).ConfigureAwait(false);
    }
}
