using System.Diagnostics.CodeAnalysis;
using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Web.Frontend;

[SuppressMessage("Performance", "CA1812", Justification = "The web host activates this scoped resolver through dependency injection.")]
internal sealed class FrontendOriginResolver : IFrontendOriginResolver
{
    private static readonly Action<ILogger, Exception?> LogRejected = LoggerMessage.Define(
        LogLevel.Debug,
        new EventId(1, "FrontendOriginRejected"),
        "The request did not present a single allowed frontend origin.");

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger<FrontendOriginResolver> _logger;
    private readonly Uri[] _allowed;
    private readonly string? _defaultOrigin;

    public FrontendOriginResolver(
        IHttpContextAccessor httpContextAccessor,
        IOptions<FrontendOptions> options,
        ILogger<FrontendOriginResolver> logger)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        var settings = options.Value;
        _allowed = Normalize(settings.AllowedOrigins);
        _defaultOrigin = settings.DefaultOrigin;
    }

    public string ResolveForCurrentRequest()
    {
        var context = _httpContextAccessor.HttpContext;
        if (context is null || _allowed.Length == 0)
        {
            return ResolveDefault();
        }

        var origins = context.Request.Headers.Origin;
        if (origins.Count == 0 || (origins.Count == 1 && string.IsNullOrWhiteSpace(origins[0])))
        {
            return ResolveDefault();
        }

        if (origins.Count == 1 && origins[0] is { } value &&
            !value.Contains(',', StringComparison.Ordinal) && TryOrigin(value, out var caller))
        {
            foreach (var configured in _allowed)
            {
                if (configured.Port == caller.Port &&
                    string.Equals(configured.Scheme, caller.Scheme, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(configured.IdnHost, caller.IdnHost, StringComparison.OrdinalIgnoreCase))
                {
                    // Never use caller spelling, credentials, path or query in generated links.
                    return configured.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
                }
            }
        }

        LogRejected(_logger, null);
        throw new CustomException("The frontend origin is not allowed.", errors: null, HttpStatusCode.BadRequest)
            .Localized("Frontend.OriginNotAllowed");
    }

    public string ResolveDefault()
    {
        if (!TryOrigin(_defaultOrigin, out var configured) || configured.UserInfo.Length != 0)
        {
            throw new CustomException("A valid default frontend origin is required.");
        }

        return _defaultOrigin!.TrimEnd('/');
    }

    internal static Uri[] Normalize(string[] origins)
    {
        ArgumentNullException.ThrowIfNull(origins);
        var allowed = new List<Uri>(origins.Length);
        foreach (string candidate in origins)
        {
            if (TryOrigin(candidate, out var parsed))
            {
                allowed.Add(parsed);
            }
        }

        return [.. allowed];
    }

    private static bool TryOrigin(string? value, [NotNullWhen(true)] out Uri? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(value) ||
            value.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character) || character == '\\') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var candidate) ||
            candidate.Scheme is not ("http" or "https"))
        {
            return false;
        }

        try
        {
            // Parsing can succeed before the internationalized name is checked.
            if (candidate.IdnHost.Length == 0)
            {
                return false;
            }
        }
        catch (UriFormatException)
        {
            return false;
        }

        parsed = candidate;
        return true;
    }
}
