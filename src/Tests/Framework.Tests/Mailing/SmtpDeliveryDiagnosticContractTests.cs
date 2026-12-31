using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Framework.Tests.Mailing;

// Implementation diagnostics only. A different transport design need not expose DeliverAsync.
// Bind its exact signature or fail. Never fall back to public delivery. The adapter handles every
// transport stage in memory and the port is invalid even if a call were routed to a real client.
[Trait("Category", "SmtpImplementationDiagnostic")]
public sealed class SmtpDeliveryDiagnosticContractTests
{
    private const string ConfigurationError = "The mail configuration is incomplete or insecure.";
    private const string InvalidMessage = "The email message is invalid.";
    private const string OneClick = "List-Unsubscribe=One-Click";
    private const string Remove = "<mailto:leave@example.invalid>, <HTTPS://example.invalid/remove>";

    [Theory]
    [InlineData(null, "Reply desk", "Common name", "common@example.invalid")]
    [InlineData("Override", "Override", "Override", "other@example.invalid")]
    [InlineData("", "", "", "other@example.invalid")]
    public async Task Envelope_preserves_blind_copies_order_and_repetitions_but_MIME_has_only_visible_recipients(
        string? name, string replyName, string senderName, string address)
    {
        var request = new MailRequest(
            ["  First <one@example.invalid>  ", "two@example.invalid", "one@example.invalid"],
            "Order confirmation",
            from: name is null ? "  " : "Ignored <other@example.invalid>",
            displayName: name,
            replyTo: "Reply desk <reply@example.invalid>",
            replyToName: name,
            cc: [" ", "copy@example.invalid", "two@example.invalid"],
            bcc: ["private@example.invalid", "", "blind@example.invalid"]);
        using var client = new OfflineClient
        {
            Inspect = envelope =>
            {
                var email = envelope.Message;
                Assert.Equal(address, envelope.Sender?.Address);
                Assert.Equal(senderName, envelope.Sender?.Name);
                Assert.Equal(senderName, email.Sender?.Name);
                Assert.Equal(address, email.Sender?.Address);
                Assert.Equal("Common name", Assert.Single(email.From.Mailboxes).Name);
                Assert.Equal(address, Assert.Single(email.From.Mailboxes).Address);
                Assert.Equal("Order confirmation", email.Subject);
                Assert.Equal("reply@example.invalid", Assert.Single(email.ReplyTo.Mailboxes).Address);
                Assert.Equal(replyName, Assert.Single(email.ReplyTo.Mailboxes).Name);
                Assert.Equal("First", email.To.Mailboxes.First().Name);
                Assert.Equal(new[] { "one@example.invalid", "two@example.invalid", "one@example.invalid" },
                    email.To.Mailboxes.Select(m => m.Address));
                Assert.Equal(new[] { "copy@example.invalid", "two@example.invalid" },
                    email.Cc.Mailboxes.Select(m => m.Address));
                Assert.Empty(email.Bcc);
                Assert.DoesNotContain(email.Headers, h => h.Id == HeaderId.Bcc);
                Assert.DoesNotContain(email.Headers, h => h.Value.Contains("private@example.invalid", StringComparison.Ordinal));
                Assert.Equal(new[]
                {
                    "one@example.invalid", "two@example.invalid", "one@example.invalid", "copy@example.invalid",
                    "two@example.invalid", "private@example.invalid", "blind@example.invalid"
                }, envelope.Recipients.ShouldNotBeNull().Select(m => m.Address));
            }
        };

        await DeliverAsync(client, request);

        Assert.Equal(new[] { "connect", "send", "quit" }, client.Steps);
        Assert.Equal(("offline.invalid", -1, SecureSocketOptions.StartTls), client.Endpoint);
        Assert.Equal("  First <one@example.invalid>  ", request.To[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_click_is_order_independent_and_allowed_extensions_and_thread_headers_survive(bool postFirst)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Fromage--2026"] = "Archive 42",
            ["x--"] = "trace",
            ["In-Reply-To"] = "<prior@example.invalid>",
            ["References"] = "<first@example.invalid>   <prior@example.invalid>"
        };
        if (postFirst)
        {
            headers.Add("List-Unsubscribe-Post", OneClick);
        }

        headers.Add("List-Unsubscribe", Remove);
        if (!postFirst)
        {
            headers.Add("List-Unsubscribe-Post", OneClick);
        }

        using var client = new OfflineClient
        {
            Inspect = envelope =>
            {
                var actual = envelope.Message.Headers;
                Assert.Equal(headers.Keys, actual.Select(h => h.Field).Where(headers.ContainsKey),
                    StringComparer.OrdinalIgnoreCase);
                Assert.Equal("Archive 42", actual["X-Fromage--2026"]);
                Assert.Equal("trace", actual["x--"]);
                Assert.Equal("<prior@example.invalid>", actual["In-Reply-To"]);
                Assert.Equal(new[] { "first@example.invalid", "prior@example.invalid" }, envelope.Message.References);
                Assert.Equal(OneClick, actual["List-Unsubscribe-Post"]);
                Assert.Equal(Remove, actual["List-Unsubscribe"]);
            }
        };

        await DeliverAsync(client, new MailRequest(["one@example.invalid"], "Thread", headers: headers));

        Assert.Equal(new[] { "connect", "send", "quit" }, client.Steps);
    }

    [Theory]
    [InlineData("Authentication")]
    [InlineData("Bcc")]
    [InlineData("Cc")]
    [InlineData("Dkim")]
    [InlineData("Envelope")]
    [InlineData("Forwarded")]
    [InlineData("From")]
    [InlineData("Mailgun")]
    [InlineData("Original")]
    [InlineData("Recipient")]
    [InlineData("Recipients")]
    [InlineData("Resent")]
    [InlineData("Return")]
    [InlineData("Route")]
    [InlineData("Sender")]
    [InlineData("SendGrid")]
    [InlineData("Ses")]
    [InlineData("Signature")]
    [InlineData("SmtpApi")]
    [InlineData("To")]
    public async Task Reserved_segments_cannot_be_hidden_inside_extension_names(string segment)
    {
        var request = Request();
        request.Headers.Add($"x-Trace-{segment}-Copy", "marker");
        await AssertRejectedAsync(request);
    }

    [Theory]
    [InlineData(" ", "value")]
    [InlineData("X-", "value")]
    [InlineData("X-É", "value")]
    [InlineData("X-Bad_Name", "value")]
    [InlineData("Subject", "replacement")]
    [InlineData("X-Trace", " ")]
    [InlineData("X-Trace", "one\r\ntwo")]
    [InlineData("X-Trace", "one\u0085two")]
    [InlineData("List-Unsubscribe-Post", OneClick)]
    [InlineData("List-Unsubscribe", "https://example.invalid/remove")]
    [InlineData("List-Unsubscribe", "<https://example.invalid/remove>,")]
    [InlineData("List-Unsubscribe", "<https://user@example.invalid/remove>")]
    [InlineData("List-Unsubscribe", "<https://example.invalid/%0dnext>")]
    [InlineData("List-Unsubscribe", "<mailto:leave@example.invalid?subject=remove>")]
    [InlineData("List-Unsubscribe", "<mailto:example.invalid>")]
    [InlineData("List-Unsubscribe", "<http://example.invalid/remove>")]
    [InlineData("List-Unsubscribe", "<relative/path>")]
    [InlineData("In-Reply-To", "prior@example.invalid")]
    [InlineData("In-Reply-To", "<local>")]
    [InlineData("References", "<first@example.invalid> <Name <last@example.invalid>>")]
    [InlineData("References", "<first@example.invalid> bad")]
    public async Task Invalid_custom_headers_fail_before_connecting(string field, string value)
    {
        var request = Request();
        request.Headers.Add(field, value);
        await AssertRejectedAsync(request);
    }

    [Theory]
    [InlineData("X-Trace", "first", "x-trace", "second")]
    [InlineData("List-Unsubscribe", Remove, "List-Unsubscribe-Post", "List-Unsubscribe=one-click")]
    [InlineData("List-Unsubscribe-Post", OneClick, "List-Unsubscribe", "<mailto:leave@example.invalid>")]
    public async Task Duplicate_names_and_inconsistent_unsubscribe_pairs_are_rejected(
        string first, string value, string second, string other)
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal) { [first] = value, [second] = other };
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject", headers: headers));
    }

    [Fact]
    public async Task All_consumed_addresses_and_names_are_validated_before_connecting()
    {
        await AssertRejectedAsync(new MailRequest([], "Subject"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid", " "], "Subject"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject", from: "local"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject", replyTo: "<bad"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject", cc: ["bad"]));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject", bcc: ["bad"]));
        await AssertRejectedAsync(new MailRequest(["\tdest@example.invalid"], "Subject"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject\r"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject", displayName: "Name\u0085"));
        await AssertRejectedAsync(new MailRequest(["dest@example.invalid"], "Subject",
            replyTo: "reply@example.invalid", replyToName: "Name\n"));
    }

    [Fact]
    public async Task An_invalid_message_uses_the_arabic_diagnostic_without_exposing_recipient_data()
    {
        using var client = new OfflineClient();
        var request = Request();
        request.Bcc.Add("invalid-recipient");

        var error = await Assert.ThrowsAsync<ArgumentException>(() => DeliverAsync(client, request, culture: "ar-OM"));

        Assert.Equal("بيانات رسالة البريد الإلكتروني غير صالحة.", error.Message);
        Assert.Null(error.ParamName);
        Assert.Empty(client.Steps);
    }

    [Theory]
    [InlineData(true, false, SecureSocketOptions.StartTls)]
    [InlineData(false, true, SecureSocketOptions.StartTls)]
    [InlineData(true, true, SecureSocketOptions.None)]
    public async Task Invalid_credential_combinations_fail_before_opening_a_session(
        bool userPresent, bool secretPresent, SecureSocketOptions security)
    {
        using var client = new OfflineClient();
        client.Settings.UserName = userPresent ? nameof(OfflineClient) : " ";
        client.Settings.Password = secretPresent ? nameof(Request) : " ";
        client.Settings.Security = security;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DeliverAsync(client, Request()));

        Assert.Equal(ConfigurationError, error.Message);
        Assert.Null(error.InnerException);
        Assert.Empty(client.Steps);
    }

    [Fact]
    public async Task Credentials_are_withheld_on_an_insecure_session_even_if_the_server_accepted_the_connection()
    {
        using var client = new OfflineClient { Secure = false };
        client.RequireAuthentication();
        client.Settings.Security = SecureSocketOptions.StartTlsWhenAvailable;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => DeliverAsync(client, Request()));

        Assert.Equal("Email delivery failed.", error.Message);
        Assert.Equal(ConfigurationError, Assert.IsType<InvalidOperationException>(error.InnerException).Message);
        Assert.Equal(new[] { "connect", "quit" }, client.Steps);
        Assert.Empty(client.Log.Entries);
    }

    [Fact]
    public async Task Secure_submission_authenticates_once_and_a_failed_quit_cannot_trigger_a_retry()
    {
        using var caller = new CancellationTokenSource();
        using var client = new OfflineClient { QuitFailure = new IOException("private transport detail") };
        client.RequireAuthentication();

        await DeliverAsync(client, Request(), ct: caller.Token);

        Assert.Equal(new[] { "connect", "authenticate", "send", "quit" }, client.Steps);
        Assert.All(client.OperationTokens, token => Assert.Equal(caller.Token, token));
        AssertCleanup(client, caller.Token);
    }

    [Theory]
    [InlineData("connect")]
    [InlineData("authenticate")]
    [InlineData("send")]
    public async Task Transport_failure_preserves_the_cause_and_only_connected_sessions_attempt_quit(string stage)
    {
        var cause = new IOException("original transport failure");
        using var client = new OfflineClient
        {
            FailureAt = stage,
            Failure = cause,
            QuitFailure = new IOException("private disconnect detail")
        };
        client.RequireAuthentication();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => DeliverAsync(client, Request(), culture: "ar-OM"));

        Assert.Equal("تعذّر إرسال البريد الإلكتروني.", error.Message);
        Assert.Same(cause, error.InnerException);
        AssertStageExit(client, stage, CancellationToken.None);
    }

    [Theory]
    [InlineData("connect")]
    [InlineData("authenticate")]
    [InlineData("send")]
    public async Task Cancellation_survives_a_failed_quit_with_its_original_token(string stage)
    {
        using var caller = new CancellationTokenSource();
        using var client = new OfflineClient
        {
            FailureAt = stage,
            Failure = new OperationCanceledException(caller.Token),
            OnFailure = caller.Cancel,
            QuitFailure = new OperationCanceledException("quit timed out")
        };
        client.RequireAuthentication();

        var error = await Assert.ThrowsAsync<OperationCanceledException>(
            () => DeliverAsync(client, Request(), ct: caller.Token));

        Assert.Equal(caller.Token, error.CancellationToken);
        Assert.True(caller.IsCancellationRequested);
        AssertStageExit(client, stage, caller.Token);
    }

    private static void AssertStageExit(OfflineClient client, string stage, CancellationToken caller)
    {
        if (stage == "connect")
        {
            Assert.Equal(new[] { "connect" }, client.Steps);
            Assert.Empty(client.Log.Entries);
            return;
        }

        string[] expected = stage == "authenticate"
            ? ["connect", "authenticate", "quit"]
            : ["connect", "authenticate", "send", "quit"];
        Assert.Equal(expected, client.Steps);
        AssertCleanup(client, caller);
    }

    private static void AssertCleanup(OfflineClient client, CancellationToken caller)
    {
        Assert.True(client.QuitToken.CanBeCanceled);
        Assert.NotEqual(caller, client.QuitToken);
        Assert.False(client.QuitToken.IsCancellationRequested);
        var entry = Assert.Single(client.Log.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(1, entry.Id.Id);
        Assert.Equal("SmtpDisconnect", entry.Id.Name);
        Assert.Equal("The SMTP session could not close cleanly.", entry.Text);
        Assert.Null(entry.Error);
    }

    private static MailRequest Request() => new(["dest@example.invalid"], "Subject", textBody: "Body");

    private static async Task AssertRejectedAsync(MailRequest request)
    {
        using var client = new OfflineClient();
        var error = await Assert.ThrowsAsync<ArgumentException>(() => DeliverAsync(client, request));
        Assert.Equal(InvalidMessage, error.Message);
        Assert.Null(error.ParamName);
        Assert.Empty(client.Steps);
    }

    private delegate Task Delivery(MailRequest request, SmtpClient client, CancellationToken ct);

    private static async Task DeliverAsync(
        OfflineClient client, MailRequest request, string culture = "en-US", CancellationToken ct = default)
    {
        var options = new MailOptions
        {
            DisplayName = "Common name",
            From = "Ignored <common@example.invalid>",
            Smtp = client.Settings
        };
        var service = new SmtpMailService(Options.Create(options), client.Log);
        var method = typeof(SmtpMailService).GetMethod("DeliverAsync",
            BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
            [typeof(MailRequest), typeof(SmtpClient), typeof(CancellationToken)]);
        var deliver = method.ShouldNotBeNull().CreateDelegate<Delivery>(service);
        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            await deliver(request, client, ct);
        }
        finally
        {
            CultureInfo.CurrentUICulture = saved;
        }
    }

    private sealed class OfflineClient : SmtpClient
    {
        private bool _connected;
        public SmtpOptions Settings { get; } = new() { Host = "offline.invalid", Port = -1 };
        public CaptureLog Log { get; } = new();
        public List<string> Steps { get; } = [];
        public List<CancellationToken> OperationTokens { get; } = [];
        public (string Host, int Port, SecureSocketOptions Security) Endpoint { get; private set; }
        public CancellationToken QuitToken { get; private set; }
        public Action<ISendRequest>? Inspect { get; init; }
        public bool Secure { get; init; } = true;
        public string? FailureAt { get; init; }
        public Exception? Failure { get; init; }
        public Action? OnFailure { get; init; }
        public Exception? QuitFailure { get; init; }
        public override bool IsConnected => _connected;
        public override bool IsSecure => Secure;

        public void RequireAuthentication()
        {
            Settings.UserName = nameof(OfflineClient);
            Settings.Password = nameof(Request);
        }

        public override Task ConnectAsync(string host, int port = 0, SecureSocketOptions options = SecureSocketOptions.Auto, CancellationToken cancellationToken = default)
        {
            Record("connect", cancellationToken);
            Endpoint = (host, port, options);
            _connected = true;
            return Task.CompletedTask;
        }

        public override Task AuthenticateAsync(Encoding encoding, ICredentials credentials, CancellationToken cancellationToken = default)
        {
            Record("authenticate", cancellationToken);
            return Task.CompletedTask;
        }

        public override Task<SendResult> SendAsync(FormatOptions options, ISendRequest request, CancellationToken cancellationToken = default)
        {
            Record("send", cancellationToken);
            Inspect?.Invoke(request);
            return Task.FromResult<SendResult>(new SmtpSendResult(SmtpStatusCode.Ok, "offline", [], []));
        }

        public override Task DisconnectAsync(bool quit, CancellationToken cancellationToken = default)
        {
            Steps.Add(quit ? "quit" : "abort");
            QuitToken = cancellationToken;
            _connected = false;
            return QuitFailure is null ? Task.CompletedTask : Task.FromException(QuitFailure);
        }

        private void Record(string stage, CancellationToken token)
        {
            Steps.Add(stage);
            OperationTokens.Add(token);
            if (stage == FailureAt && Failure is not null)
            {
                OnFailure?.Invoke();
                throw Failure;
            }
        }
    }

    private sealed class CaptureLog : ILogger<SmtpMailService>
    {
        public List<(LogLevel Level, EventId Id, string Text, Exception? Error)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, eventId, formatter(state, exception), exception));
    }
}
