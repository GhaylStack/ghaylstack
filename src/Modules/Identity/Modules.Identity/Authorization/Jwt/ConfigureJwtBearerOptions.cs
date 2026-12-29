using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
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
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GhaylStack.Modules.Identity.Authorization.Jwt;

public class ConfigureJwtBearerOptions : IConfigureNamedOptions<JwtBearerOptions>
{
    private const string FailureItem = "JwtAuthFailure";
    private const string Rejected = "Rejected bearer token";
    private const string Inactive = "Inactive session or impersonation grant";
    private const string Missing = "Missing Authorization header";
    private const string SchemeMismatch = "Authorization scheme mismatch";

    private readonly JwtOptions _jwt;
    private readonly IHostEnvironment _environment;

    public ConfigureJwtBearerOptions(
        IOptions<JwtOptions> options,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        _jwt = options.Value;
        _environment = environment;
    }

    public void Configure(JwtBearerOptions options) => Configure(null, options);

    public void Configure(string? name, JwtBearerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!string.Equals(name, JwtBearerDefaults.AuthenticationScheme, StringComparison.Ordinal))
        {
            return;
        }

        options.RequireHttpsMetadata = true;
        options.SaveToken = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.SigningKey)),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuer = true,
            ValidIssuer = _jwt.Issuer,
            ValidateAudience = true,
            RequireAudience = true,
            ValidAudience = _jwt.Audience,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromMinutes(2),
            RoleClaimType = ClaimTypes.Role
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = ReadHubTokenAsync,
            OnTokenValidated = AuthorizeSessionAsync,
            OnAuthenticationFailed = RejectAsync,
            OnChallenge = ChallengeAsync,
            OnForbidden = static _ => throw new ForbiddenException()
        };
    }

    private static Task ReadHubTokenAsync(MessageReceivedContext context)
    {
        var request = context.Request;
        if ((request.Path.StartsWithSegments("/notifications", StringComparison.OrdinalIgnoreCase) ||
             request.Path.StartsWithSegments("/api/v1/realtime/hub", StringComparison.OrdinalIgnoreCase))
            && request.Query.TryGetValue("access_token", out var values))
        {
            if (values.Count > 1)
            {
                RecordFailure(context.HttpContext, Rejected);
                context.Fail(Rejected);
            }
            else if (values.Count == 1 && !string.IsNullOrEmpty(values[0]))
            {
                context.Token = values[0];
            }
        }

        return Task.CompletedTask;
    }

    private static async Task AuthorizeSessionAsync(TokenValidatedContext context)
    {
        var http = context.HttpContext;
        if (!await SessionAccess.IsAllowedAsync(context.Principal, http.RequestServices, http.RequestAborted)
            .ConfigureAwait(false))
        {
            RecordFailure(http, Inactive);
            context.Fail(Inactive);
        }
    }

    private static Task RejectAsync(AuthenticationFailedContext context)
    {
        context.HttpContext.RequestAborted.ThrowIfCancellationRequested();
        RecordFailure(context.HttpContext, Rejected);
        context.Fail(Rejected);
        return Task.CompletedTask;
    }

    private async Task ChallengeAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();
        if (context.Response.HasStarted)
        {
            return;
        }

        var http = context.HttpContext;
        var localizer = http.RequestServices.GetRequiredService<IStringLocalizer<SharedResources>>();
        var problem = new ProblemDetails
        {
            Type = "https://datatracker.ietf.org/doc/html/rfc7235#section-3.1",
            Title = localizer["Error.Unauthorized"],
            Detail = localizer["Error.AuthenticationRequired"],
            Status = StatusCodes.Status401Unauthorized,
            Instance = JwtDiagnostics.Sanitize(http.Request.Path.Value)
        };
        if (!string.IsNullOrEmpty(http.TraceIdentifier))
        {
            problem.Extensions["traceId"] = http.TraceIdentifier;
        }

        if (_environment.IsDevelopment())
        {
            var category = http.Items[FailureItem] switch
            {
                Inactive => Inactive,
                Rejected => Rejected,
                _ => HeaderCategory(http.Request)
            };
            problem.Extensions["reason"] = category;
            if (http.Items[FailureItem] is not (Inactive or Rejected))
            {
                RecordFailure(http, category);
            }
        }

        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await http.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json",
            cancellationToken: http.RequestAborted).ConfigureAwait(false);
    }

    private static string HeaderCategory(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header))
        {
            return Missing;
        }

        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? Rejected : SchemeMismatch;
    }

    private static void RecordFailure(HttpContext http, string category)
    {
        http.Items[FailureItem] = category;
        JwtDiagnostics.Warn(http.RequestServices, category, http.Request.Method, http.Request.Path.Value);
    }
}

internal static class JwtDiagnostics
{
    private static readonly Action<ILogger, string, string, string, Exception?> LogFailure =
        LoggerMessage.Define<string, string, string>(LogLevel.Warning, new EventId(1, "JwtFailure"),
            "Authentication rejected. {Reason} {Method} {Path}");

    internal static void Warn(IServiceProvider services, string category, string? method = null, string? path = null)
    {
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger("Ghayl.Identity.JwtAuth");
        if (logger is not null)
        {
            LogFailure(logger, category, Sanitize(method), Sanitize(path), null);
        }
    }

    internal static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        int query = value.IndexOf('?', StringComparison.Ordinal);
        string text = query < 0 ? value : value[..query];
        return string.Concat(text.Select(ch => char.IsControl(ch) || ch is '\u2028' or '\u2029' ? ' ' : ch));
    }
}

// Match reserved types case-insensitively for detection, then require the
// canonical spelling. Other identity readers may otherwise see different data.
internal sealed class TokenBindings
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        ClaimConstants.ActorSubject, ClaimConstants.ActorTenant, ClaimConstants.SessionId,
        ClaimConstants.Tenant, JwtRegisteredClaimNames.Jti, JwtRegisteredClaimNames.Sub,
        ClaimTypes.NameIdentifier
    };

    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    private TokenBindings() { }

    internal string? Actor => _values.GetValueOrDefault(ClaimConstants.ActorSubject);
    internal string? Home => _values.GetValueOrDefault(ClaimConstants.ActorTenant);
    internal string? Tenant => _values.GetValueOrDefault(ClaimConstants.Tenant);
    internal string? Session => _values.GetValueOrDefault(ClaimConstants.SessionId);
    internal string? Jti => _values.GetValueOrDefault(JwtRegisteredClaimNames.Jti);
    internal string? Subject => _values.GetValueOrDefault(ClaimTypes.NameIdentifier);

    internal static TokenBindings? Read(IEnumerable<Claim> claims)
    {
        var result = new TokenBindings();
        int subjects = 0;
        bool hasSub = false;
        foreach (var claim in claims)
        {
            if (!Reserved.TryGetValue(claim.Type, out string? canonical))
            {
                continue;
            }

            if (claim.Type != canonical || string.IsNullOrWhiteSpace(claim.Value))
            {
                return null;
            }

            // One raw subject plus its .NET alias can appear as two identical
            // NameIdentifier claims after the bearer provider's inbound map.
            if (canonical is JwtRegisteredClaimNames.Sub or ClaimTypes.NameIdentifier)
            {
                if (++subjects > 2 || (canonical == JwtRegisteredClaimNames.Sub && hasSub)
                    || (result.Subject is not null && result.Subject != claim.Value))
                {
                    return null;
                }

                hasSub |= canonical == JwtRegisteredClaimNames.Sub;
                result._values[ClaimTypes.NameIdentifier] = claim.Value;
            }
            else if (!result._values.TryAdd(canonical, claim.Value))
            {
                return null;
            }
        }

        return result;
    }
}

internal static class SessionAccess
{
    internal static async Task<bool> IsAllowedAsync(ClaimsPrincipal? principal, IServiceProvider services, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (principal?.Identities.Take(2).ToArray() is not [{ IsAuthenticated: true } identity])
        {
            return false;
        }

        var token = TokenBindings.Read(identity.Claims);
        if (token is null)
        {
            return false;
        }

        try
        {
            if (token.Actor is not null || token.Home is not null)
            {
                return await CheckGrantAsync(token, services, ct).ConfigureAwait(false);
            }

            if (token.Session is null)
            {
                // Previously issued ordinary tokens may have only a JWT ID.
                return true;
            }

            return token is { Tenant: not null, Subject: not null, Session.Length: 36 }
                && Guid.TryParseExact(token.Session, "D", out Guid id) && id != Guid.Empty
                && await BoundSession.IsActiveAsync(services, token.Tenant, token.Subject, id, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            ct.ThrowIfCancellationRequested();
            JwtDiagnostics.Warn(services, "Session verification unavailable");
            return false;
        }
    }

    private static async Task<bool> CheckGrantAsync(TokenBindings token, IServiceProvider services, CancellationToken ct)
    {
        if (token is not { Actor: not null, Home: not null, Subject: not null, Tenant: not null, Jti: not null, Session: null })
        {
            return false;
        }

        var scope = services.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var grants = scope.ServiceProvider.GetRequiredService<IImpersonationGrantService>();
        if (grants is ImpersonationGrantService store)
        {
            var expected = new ImpersonationBinding(token.Actor, token.Home, token.Subject, token.Tenant);
            return !await store.IsUnavailableAsync(token.Jti, expected, ct).ConfigureAwait(false);
        }

        return !await grants.IsRevokedOrEndedAsync(token.Jti, ct).ConfigureAwait(false);
    }
}

internal sealed class SessionHubFilter : IHubFilter
{
    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        ArgumentNullException.ThrowIfNull(invocationContext);
        ArgumentNullException.ThrowIfNull(next);
        var caller = invocationContext.Context;
        if (!await SessionAccess.IsAllowedAsync(
            caller.User, invocationContext.ServiceProvider, caller.ConnectionAborted).ConfigureAwait(false))
        {
            caller.Abort();
            throw new HubException("Session is no longer active.");
        }

        return await next(invocationContext).ConfigureAwait(false);
    }
}
