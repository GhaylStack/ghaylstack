using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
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
    private const string FailureKey = "JwtAuthFailure";
    private const string Rejected = "Rejected bearer token";
    private const string Inactive = "Inactive session or impersonation grant";
    private static readonly TimeSpan TokenClockSkew = TimeSpan.FromMinutes(2);
    private static readonly ImmutableArray<PathString> QueryTokenRoots =
    [
        new("/notifications"),
        new("/api/v1/realtime/hub")
    ];

    private readonly JwtOptions _policy;
    private readonly IHostEnvironment _environment;

    public ConfigureJwtBearerOptions(
        IOptions<JwtOptions> options,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        _policy = options.Value;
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

        var validation = ValidationPolicy(_policy);
        var events = new JwtBearerEvents
        {
            OnMessageReceived = ReadHubToken,
            OnTokenValidated = VerifySessionAsync,
            OnAuthenticationFailed = AuthenticationFailed,
            OnForbidden = static _ => throw new ForbiddenException(),
            OnChallenge = ChallengeAsync
        };

        options.RequireHttpsMetadata = true;
        options.SaveToken = false;
        options.IncludeErrorDetails = false;
        options.TokenValidationParameters = validation;
        options.Events = events;
    }

    private static TokenValidationParameters ValidationPolicy(JwtOptions policy) => new()
    {
        RequireSignedTokens = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(policy.SigningKey)),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ValidateIssuer = true,
        ValidIssuer = policy.Issuer,
        RequireAudience = true,
        ValidateAudience = true,
        ValidAudience = policy.Audience,
        RequireExpirationTime = true,
        ValidateLifetime = true,
        ClockSkew = TokenClockSkew,
        RoleClaimType = ClaimTypes.Role
    };

    private static bool AllowsQueryToken(PathString path)
    {
        foreach (var root in QueryTokenRoots)
        {
            if (path.StartsWithSegments(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static Task ReadHubToken(MessageReceivedContext context)
    {
        if (!AllowsQueryToken(context.Request.Path))
        {
            return Task.CompletedTask;
        }

        var values = context.Request.Query["access_token"];
        if (values.Count > 1)
        {
            Record(context.HttpContext, Rejected);
            context.Fail(Rejected);
        }
        else if (values.Count == 1 && !string.IsNullOrEmpty(values[0]))
        {
            context.Token = values[0];
        }

        return Task.CompletedTask;
    }

    private static async Task VerifySessionAsync(TokenValidatedContext context)
    {
        var http = context.HttpContext;
        if (!await SessionAccess.IsAllowedAsync(context.Principal, http.RequestServices, http.RequestAborted))
        {
            Record(http, Inactive);
            context.Fail(Inactive);
        }
    }

    private static Task AuthenticationFailed(AuthenticationFailedContext context)
    {
        context.HttpContext.RequestAborted.ThrowIfCancellationRequested();
        Record(context.HttpContext, Rejected);
        context.Fail(Rejected);
        return Task.CompletedTask;
    }

    private Task ChallengeAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();
        if (context.Response.HasStarted)
        {
            return Task.CompletedTask;
        }

        var http = context.HttpContext;
        var reason = Classify(http);
        var messages = http.RequestServices.GetRequiredService<IStringLocalizer<SharedResources>>();
        var problem = new ProblemDetails
        {
            Type = "https://datatracker.ietf.org/doc/html/rfc7235#section-3.1",
            Status = StatusCodes.Status401Unauthorized,
            Title = messages["Error.Unauthorized"].Value,
            Detail = messages["Error.AuthenticationRequired"].Value,
            Instance = JwtDiagnostics.Sanitize(http.Request.Path.Value)
        };

        if (!string.IsNullOrEmpty(http.TraceIdentifier))
        {
            problem.Extensions["traceId"] = http.TraceIdentifier;
        }

        if (_environment.IsDevelopment())
        {
            problem.Extensions["reason"] = reason;
        }

        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return http.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: http.RequestAborted);
    }

    private static string Classify(HttpContext http)
    {
        http.Items.TryGetValue(FailureKey, out var previous);
        if (previous is string known && known is Inactive or Rejected)
        {
            return known;
        }

        var authorization = http.Request.Headers.Authorization.ToString();
        string reason;
        if (string.IsNullOrWhiteSpace(authorization))
        {
            reason = "Missing Authorization header";
        }
        else if (authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            reason = Rejected;
        }
        else
        {
            reason = "Authorization scheme mismatch";
        }

        if (!string.Equals(previous as string, reason, StringComparison.Ordinal))
        {
            Record(http, reason);
        }

        return reason;
    }

    private static void Record(HttpContext http, string reason)
    {
        http.Items[FailureKey] = reason;
        JwtDiagnostics.Warn(http.RequestServices, reason, http.Request.Method, http.Request.Path.Value);
    }
}

internal static class JwtDiagnostics
{
    private static readonly Action<ILogger, string, string, string, Exception?> LogFailure =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(1, "JwtFailure"),
            "JWT authentication failed: {Reason} for {Method} {Path}");

    internal static void Warn(IServiceProvider services, string category, string? method = null, string? path = null)
    {
        if (services?.GetService<ILoggerFactory>() is { } factory)
        {
            var logger = factory.CreateLogger("Ghayl.Identity.JwtAuth");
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
        int length = query < 0 ? value.Length : query;
        for (int i = 0; i < length; i++)
        {
            if (UnsafeCharacter(value[i]))
            {
                return string.Create(length, value, static (text, source) =>
                {
                    for (int index = 0; index < text.Length; index++)
                    {
                        text[index] = UnsafeCharacter(source[index]) ? ' ' : source[index];
                    }
                });
            }
        }

        return value[..length];
    }

    private static bool UnsafeCharacter(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';
}

internal sealed class TokenBindings
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "act_sub", "act_tenant", "tenant", "ghayl_session_id", "jti", "sub", ClaimTypes.NameIdentifier
    };

    private TokenBindings(string? actor, string? home, string? tenant, string? session, string? jti, string? subject)
    {
        Actor = actor;
        Home = home;
        Tenant = tenant;
        Session = session;
        Jti = jti;
        Subject = subject;
    }

    public string? Actor { get; }
    public string? Home { get; }
    public string? Tenant { get; }
    public string? Session { get; }
    public string? Jti { get; }
    public string? Subject { get; }

    internal static TokenBindings? Read(IEnumerable<Claim> claims)
    {
        string? actor = null, home = null, tenant = null, session = null, jti = null, subject = null;
        bool rawSubject = false;
        int subjectCount = 0;

        foreach (var claim in claims)
        {
            if (!Reserved.TryGetValue(claim.Type, out var name))
            {
                continue;
            }

            string value = claim.Value;
            if (!string.Equals(name, claim.Type, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            switch (name)
            {
                case "act_sub" when actor is null:
                    actor = value;
                    break;
                case "act_tenant" when home is null:
                    home = value;
                    break;
                case "tenant" when tenant is null:
                    tenant = value;
                    break;
                case "ghayl_session_id" when session is null:
                    session = value;
                    break;
                case "jti" when jti is null:
                    jti = value;
                    break;
                case "sub":
                case ClaimTypes.NameIdentifier:
                    // Mapping can turn a raw sub into a second NameIdentifier.
                    if (subjectCount == 2 || (name == "sub" && rawSubject) ||
                        (subject is not null && subject != value))
                    {
                        return null;
                    }

                    rawSubject |= name == "sub";
                    subject = value;
                    subjectCount++;
                    break;
                default:
                    return null;
            }
        }

        return new TokenBindings(actor, home, tenant, session, jti, subject);
    }
}

internal static class SessionAccess
{
    internal static async Task<bool> IsAllowedAsync(
        ClaimsPrincipal? principal,
        IServiceProvider services,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (principal is null)
        {
            return false;
        }

        try
        {
            var binding = ReadIdentity(principal);
            if (binding is null)
            {
                return false;
            }

            if (binding.Actor is not null || binding.Home is not null)
            {
                return await VerifyGrantAsync(binding, services, ct);
            }

            if (binding.Session is null)
            {
                return true;
            }

            return binding.Subject is not null &&
                binding.Tenant is not null &&
                binding.Session.Length == 36 &&
                Guid.TryParseExact(binding.Session, "D", out var sessionId) &&
                sessionId != Guid.Empty &&
                await BoundSession.IsActiveAsync(services, binding.Tenant, binding.Subject, sessionId, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            ct.ThrowIfCancellationRequested();
            JwtDiagnostics.Warn(services, "Session verification unavailable");
            return false;
        }
    }

    private static TokenBindings? ReadIdentity(ClaimsPrincipal principal)
    {
        using var identities = principal.Identities.GetEnumerator();
        if (!identities.MoveNext() ||
            identities.Current is not { IsAuthenticated: true } identity ||
            identities.MoveNext())
        {
            return null;
        }

        return TokenBindings.Read(identity.Claims);
    }

    private static async Task<bool> VerifyGrantAsync(TokenBindings binding, IServiceProvider services, CancellationToken ct)
    {
        if (binding.Actor is null || binding.Home is null || binding.Subject is null ||
            binding.Tenant is null || binding.Jti is null || binding.Session is not null)
        {
            return false;
        }

        await using var scope = services.CreateAsyncScope();
        var grants = scope.ServiceProvider.GetRequiredService<IImpersonationGrantService>();
        if (grants is not IImpersonationGrantAuthority authority)
        {
            JwtDiagnostics.Warn(services, "Session verification unavailable");
            return false;
        }

        var expected = new ImpersonationBinding(binding.Actor, binding.Home, binding.Subject, binding.Tenant);
        return !await authority.IsUnavailableAsync(binding.Jti, expected, ct);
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
        if (!await SessionAccess.IsAllowedAsync(caller.User, invocationContext.ServiceProvider, caller.ConnectionAborted))
        {
            caller.Abort();
            throw new HubException("Session is no longer active.");
        }

        return await next(invocationContext);
    }
}
