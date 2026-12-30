using System.Diagnostics;
using System.Globalization;
using System.Resources;
using FluentValidation;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Web.Exceptions;

public partial class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IStringLocalizer<SharedResources> localizer,
    IStringLocalizerFactory localizerFactory) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);
        cancellationToken.ThrowIfCancellationRequested();

        var previous = CultureInfo.CurrentUICulture;
        try
        {
            var culture = httpContext.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture;
            if (culture is not null)
            {
                CultureInfo.CurrentUICulture = culture;
                if (culture.Name.Length > 0)
                {
                    httpContext.Response.Headers.ContentLanguage = culture.Name;
                }
            }

            var problem = Describe(exception);
            var status = problem.Status ?? StatusCodes.Status500InternalServerError;
            var requestId = Identifier(httpContext.TraceIdentifier) ?? Guid.NewGuid().ToString("N");
            var severity = status >= 500 ? LogLevel.Error : LogLevel.Warning;
            if (logger.IsEnabled(severity))
            {
                // Exception middleware can clear or replace the endpoint while unwinding.
                var failed = httpContext.Features.Get<IExceptionHandlerFeature>()?.Endpoint;
                var route = ((failed ?? httpContext.GetEndpoint()) as RouteEndpoint)?.RoutePattern.RawText;
                var exceptionType = exception.GetType().Name;
                ReportFailure(logger, severity, route ?? "(unmatched)", status, exceptionType, requestId);
            }

            problem.Instance = httpContext.Request.Path.Value;
            var trace = Activity.Current?.TraceId;
            problem.Extensions["traceId"] = trace.HasValue && trace.Value != default
                ? trace.Value.ToString()
                : requestId;
            var correlation = httpContext.Request.Headers["X-Correlation-ID"].FirstOrDefault();
            problem.Extensions["correlationId"] = Identifier(correlation) ?? requestId;

            httpContext.Response.StatusCode = status;
            await httpContext.Response.WriteAsJsonAsync(
                problem, options: null, contentType: "application/problem+json", cancellationToken)
                .ConfigureAwait(false);
            return true;
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private ProblemDetails Describe(Exception exception)
    {
        switch (exception)
        {
            case ValidationException validation:
                var invalid = SharedProblem(400, "Error.Validation");
                invalid.Type = "https://tools.ietf.org/html/rfc7231#section-6.5.1";
                invalid.Extensions["errors"] = validation.Errors
                    .GroupBy(failure => failure.PropertyName, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.Select(failure => failure.ErrorMessage).ToArray(),
                        StringComparer.Ordinal);
                return invalid;

            case CustomException custom:
                int status = (int)custom.StatusCode;
                var problem = ClientProblem(custom, status, TitleKey(status));
                if (custom.ErrorMessages is { Count: > 0 } errors)
                {
                    problem.Extensions["errors"] = errors;
                }

                return problem;

            case UnauthorizedAccessException:
                return ClientProblem(exception, 401, "Error.Unauthorized");

            case KeyNotFoundException:
                return ClientProblem(exception, 404, "Error.NotFound");

            case BadHttpRequestException badRequest:
                return ClientProblem(badRequest, badRequest.StatusCode, "Error.BadRequest");

            default:
                return SharedProblem(500, "Error.Unexpected");
        }
    }

    private ProblemDetails SharedProblem(int status, string key) => new()
    {
        Status = status,
        Title = localizer[key].Value,
        Detail = localizer[key + ".Detail"].Value
    };

    private static string? TitleKey(int status) => status switch
    {
        400 => "Error.BadRequest",
        401 => "Error.Unauthorized",
        403 => "Error.Forbidden",
        404 => "Error.NotFound",
        409 => "Error.Conflict",
        412 => "Error.PreconditionFailed",
        _ => null
    };

    private ProblemDetails ClientProblem(Exception exception, int status, string? titleKey)
    {
        var title = titleKey is null ? null : localizer[titleKey];
        var problem = new ProblemDetails
        {
            Status = status,
            Title = title is { ResourceNotFound: false } ? title.Value : exception.GetType().Name
        };

        if (exception is ILocalizableMessage message && !string.IsNullOrWhiteSpace(message.MessageKey))
        {
            problem.Extensions["code"] = message.MessageKey;
            problem.Detail = Translate(message, message.MessageKey);
        }

        problem.Detail ??= ClientText(exception.Message) ?? problem.Title;
        return problem;
    }

    private string? Translate(ILocalizableMessage message, string key)
    {
        try
        {
            var catalog = message.ResourceSource is { } source && source != typeof(SharedResources)
                ? localizerFactory.Create(source)
                : localizer;
            var args = message.MessageArgs?.Select(value =>
                value is Enum member ? TranslateMember(catalog, member) : value).ToArray();
            var text = args is { Length: > 0 } ? catalog[key, args] : catalog[key];
            return text.ResourceNotFound ? null : text.Value;
        }
        catch (Exception error) when (error is FormatException or MissingManifestResourceException
            or MissingSatelliteAssemblyException)
        {
            return null;
        }
    }

    private static object TranslateMember(IStringLocalizer catalog, Enum member)
    {
        var label = catalog[$"{member.GetType().Name}.{member}"];
        return label.ResourceNotFound ? member : label.Value;
    }

    // Recognized exceptions may provide a short client-facing sentence as a fallback.
    // Exclude structured data, paths, addresses, stack frames and credential-like text.
    private static string? ClientText(string message)
    {
        if (message.Length is 0 or > 256 || string.IsNullOrWhiteSpace(message)
            || message.Any(c => !(char.IsLetter(c) || char.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark
                || c is ' ' or '-' or '.' or ',' or '!' or '?' or '،' or '؟')))
        {
            return null;
        }

        ReadOnlySpan<string> diagnostics = ["Bearer ", "Authorization", "password", "secret", "token",
            "Exception", "System.", "SELECT ", "INSERT ", "UPDATE ", "DELETE ", "Redis "];
        foreach (var marker in diagnostics)
        {
            if (message.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return message;
    }

    private static string? Identifier(string? value) =>
        value is { Length: > 0 and <= 128 }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':')
            ? value
            : null;

    [LoggerMessage(EventId = 1, SkipEnabledCheck = true,
        Message = "HTTP {Route} returned {Status} for {ExceptionType} (trace {TraceId})")]
    private static partial void ReportFailure(ILogger logger, LogLevel level,
        string route, int status, string exceptionType, string traceId);
}
