using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace GhaylStack.Framework.Jobs;

public sealed class HangfireCustomBasicAuthenticationFilter : IDashboardAuthorizationFilter
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly ILogger<HangfireCustomBasicAuthenticationFilter> _logger;

    public HangfireCustomBasicAuthenticationFilter()
        : this(NullLogger<HangfireCustomBasicAuthenticationFilter>.Instance)
    {
    }

    public HangfireCustomBasicAuthenticationFilter(ILogger<HangfireCustomBasicAuthenticationFilter> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public string User { get; set; } = string.Empty;
    public string Pass { get; set; } = string.Empty;

    public bool Authorize(DashboardContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.GetHttpContext();
        if (!string.IsNullOrWhiteSpace(User) && !string.IsNullOrWhiteSpace(Pass)
            && ReadCredentials(http.Request.Headers.Authorization) is { } credentials
            && !credentials.AreInvalid() && credentials.CredentialsMatch(User, Pass))
        {
            _logger.LogInformation("Hangfire dashboard access granted.");
            return true;
        }

        http.Response.StatusCode = StatusCodes.Status401Unauthorized;
        http.Response.Headers.WWWAuthenticate = "Basic realm=\"Hangfire Dashboard\"";
        _logger.LogInformation("Hangfire dashboard access denied.");
        return false;
    }

    private static BasicAuthenticationTokens? ReadCredentials(StringValues headers)
    {
        if (headers.Count != 1 || !AuthenticationHeaderValue.TryParse(headers[0], out var authorization)
            || !authorization.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(authorization.Parameter)
            || authorization.Parameter.Any(char.IsWhiteSpace))
        {
            return null;
        }

        var bytes = new byte[authorization.Parameter.Length];
        try
        {
            if (!Convert.TryFromBase64String(authorization.Parameter, bytes, out var count))
            {
                return null;
            }

            var fields = StrictUtf8.GetString(bytes, 0, count).Split(':', 3);
            return new BasicAuthenticationTokens(fields);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}

public sealed class BasicAuthenticationTokens
{
    private readonly bool _hasPair;

    public BasicAuthenticationTokens(string[] tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        Username = tokens.Length > 0 ? tokens[0] : null;
        Password = tokens.Length > 1 ? tokens[1] : null;
        _hasPair = tokens.Length == 2;
    }

    public string? Username { get; }
    public string? Password { get; }

    public bool AreInvalid() =>
        !_hasPair || string.IsNullOrWhiteSpace(Username) || string.IsNullOrWhiteSpace(Password);

    public bool CredentialsMatch(string user, string pass)
    {
        if (Username is null || Password is null || user is null || pass is null)
        {
            return false;
        }

        var matchedUser = SameText(Username, user);
        var matchedPassword = SameText(Password, pass);
        return matchedUser && matchedPassword;
    }

    private static bool SameText(string left, string right) => CryptographicOperations.FixedTimeEquals(
        MemoryMarshal.AsBytes(left.AsSpan()), MemoryMarshal.AsBytes(right.AsSpan()));
}
