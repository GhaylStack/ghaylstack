using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SendGrid;
using SendGrid.Helpers.Mail;
using ProviderError = SendGrid.Helpers.Errors.Model;

namespace GhaylStack.Framework.Mailing.Services;

public sealed class SendGridMailService : IMailService
{
    private static readonly Action<ILogger, string, Exception?> LogRejection = LoggerMessage.Define<string>(
        LogLevel.Error,
        new EventId(1, "SendGridRejected"),
        "SendGrid rejected the message with HTTP status {StatusCode}.");

    private readonly MailOptions _settings;
    private readonly ISendGridClient _client;
    private readonly ILogger<SendGridMailService> _logger;

    public SendGridMailService(IOptions<MailOptions> settings, ISendGridClient client, ILogger<SendGridMailService> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(logger);
        _settings = settings.Value;
        _client = client;
        _logger = logger;
    }

    public async Task SendAsync(MailRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var provider = _settings.SendGrid;
        if (string.IsNullOrWhiteSpace(provider?.ApiKey))
        {
            throw new InvalidOperationException("The SendGrid API key is missing.");
        }

        if (request.To.Count == 0 || string.IsNullOrWhiteSpace(request.To[0]))
        {
            throw new InvalidOperationException("A primary mail recipient is required.");
        }

        var message = Compose(request, provider, ct);
        int? status = await SubmitAsync(message, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (status is >= 200 and < 300)
        {
            return;
        }

        if (status is 429 or (>= 500 and < 600))
        {
            throw new InvalidOperationException($"Temporary SendGrid failure (HTTP {status}, {(HttpStatusCode)status}).");
        }

        LogRejection(_logger, status?.ToString(CultureInfo.InvariantCulture) ?? "4xx", null);
    }

    private async Task<int?> SubmitAsync(SendGridMessage message, CancellationToken ct)
    {
        // Provider responses and transport exceptions can echo recipients and credentials.
        // Do not retain their text or inner exceptions on a background job.
        try
        {
            var response = await _client.SendEmailAsync(message, ct).ConfigureAwait(false);
            using var body = response.Body;
            return (int)response.StatusCode;
        }
        catch (OperationCanceledException canceled)
        {
            throw new OperationCanceledException(
                "SendGrid delivery was canceled.", ct.IsCancellationRequested ? ct : canceled.CancellationToken);
        }
        catch (HttpRequestException transport)
        {
            if (transport.StatusCode is { } code && (int)code >= 300)
            {
                return (int)code;
            }

            throw new HttpRequestException(transport.HttpRequestError, "The SendGrid transport failed.");
        }
        catch (Exception error) when (error is ProviderError.RequestErrorException or ProviderError.SendGridInternalException)
        {
            return ProviderStatus(error);
        }
        catch (Exception)
        {
            throw new InvalidOperationException("The SendGrid client failed during delivery.");
        }
    }

    private static int? ProviderStatus(Exception error)
    {
        // The SDK can be configured to throw instead of returning a Response.
        // Its exception envelope contains a numeric status alongside private fields.
        try
        {
            using var envelope = JsonDocument.Parse(error.Message);
            if (envelope.RootElement.ValueKind == JsonValueKind.Object &&
                envelope.RootElement.TryGetProperty("ErrorHttpStatusCode", out var field) &&
                field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out int status) &&
                status is >= 400 and < 600)
            {
                return status;
            }
        }
        catch (JsonException)
        {
            // Some clients only supply the exception type.
        }

        return error switch
        {
            ProviderError.TooManyRequestsException => 429,
            ProviderError.BadRequestException => 400,
            ProviderError.UnauthorizedException => 401,
            ProviderError.ForbiddenException => 403,
            ProviderError.NotFoundException => 404,
            ProviderError.MethodNotAllowedException => 405,
            ProviderError.PayloadTooLargeException => 413,
            ProviderError.UnsupportedMediaTypeException => 415,
            ProviderError.ServerUnavailableException => 500,
            ProviderError.ServiceNotAvailableException => 503,
            ProviderError.RequestErrorException => null,
            _ => throw new InvalidOperationException("Temporary SendGrid failure (HTTP 5xx).")
        };
    }

    private SendGridMessage Compose(MailRequest request, SendGridOptions provider, CancellationToken ct)
    {
        var message = new SendGridMessage
        {
            From = new EmailAddress(
                request.From ?? provider.From ?? _settings.From,
                request.DisplayName ?? provider.DisplayName ?? _settings.DisplayName),
            Subject = request.Subject
        };

        // Populate the ordered MIME parts before handing the message to the client.
        if ((request.TextBody ?? request.Body) is { } plain)
        {
            message.AddContent("text/plain", plain);
        }

        if (request.Body is { } html)
        {
            message.AddContent("text/html", html);
        }

        // This transport has one primary recipient. Never promote other addresses to visible recipients.
        message.AddTo(request.To[0]);
        foreach (string address in request.Cc)
        {
            message.AddCc(address);
        }

        foreach (string address in request.Bcc)
        {
            message.AddBcc(address);
        }

        if (!string.IsNullOrWhiteSpace(request.ReplyTo))
        {
            message.ReplyTo = new EmailAddress(request.ReplyTo, request.ReplyToName);
        }

        foreach (var (filename, content) in request.AttachmentData)
        {
            ct.ThrowIfCancellationRequested();
            message.AddAttachment(filename, Convert.ToBase64String(content));
        }

        return message;
    }
}
