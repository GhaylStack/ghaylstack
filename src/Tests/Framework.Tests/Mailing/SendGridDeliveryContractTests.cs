using System.Globalization;
using System.Net;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SendGrid;
using SendGrid.Helpers.Mail;
using Provider = SendGrid.Helpers.Errors.Model;

namespace Framework.Tests.Mailing;

public sealed class SendGridDeliveryContractTests
{
    private const string Recipient = "recipient@example.invalid";
    private const string MissingKey = "The SendGrid API key is missing.";
    private const string MissingRecipient = "A primary mail recipient is required.";
    private const string PrivateDetail = "private provider text for recipient@example.invalid";
    private const string ClientFailure = "The SendGrid client failed during delivery.";
    private const string AttachmentName = "z/ ملف.bin";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ConstructorChecksDependenciesInOrderBeforeReadingOptions()
    {
        var options = Substitute.For<IOptions<MailOptions>>();
        var client = Substitute.For<ISendGridClient>();
        Assert.Throws<ArgumentNullException>("settings", () =>
            new SendGridMailService(settings: null!, client: null!, logger: null!));
        Assert.Throws<ArgumentNullException>("client", () => new SendGridMailService(options, null!, null!));
        Assert.Throws<ArgumentNullException>("logger", () => new SendGridMailService(options, client, null!));
        Assert.Empty(options.ReceivedCalls());
        Assert.Empty(client.ReceivedCalls());
    }

    [Fact]
    public async Task ConstructorRetainsTheOptionsObjectAndUsesCurrentSenderFieldsIndependently()
    {
        var delivery = new Delivery();
        var options = Substitute.For<IOptions<MailOptions>>();
        options.Value.Returns(delivery.Settings, new MailOptions());
        var service = new SendGridMailService(options, delivery.Client, delivery.Log);
        Assert.Single(options.ReceivedCalls());
        delivery.Settings.SendGrid = new SendGridOptions { ApiKey = "unused", DisplayName = "Updated name" };
        delivery.Settings.From = "updated@example.invalid";

        await service.SendAsync(Request(), Ct);

        var message = delivery.SingleSubmission(Ct);
        Assert.Equal("updated@example.invalid", message.From.Email);
        Assert.Equal("Updated name", message.From.Name);
        Assert.Single(options.ReceivedCalls());
    }

    [Fact]
    public async Task NullRequestFaultsTheTaskBeforeCancellationWhichPrecedesProviderAccess()
    {
        var delivery = new Delivery();
        var options = Substitute.For<IOptions<MailOptions>>();
        options.Value.Returns((MailOptions)null!);
        var service = new SendGridMailService(options, delivery.Client, delivery.Log);
        var canceled = new CancellationToken(canceled: true);

        var invalid = service.SendAsync(request: null!, ct: canceled);
        await Assert.ThrowsAsync<ArgumentNullException>("request", () => invalid);
        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.SendAsync(Request(), canceled));
        Assert.Equal(canceled, stopped.CancellationToken);
        await Assert.ThrowsAsync<NullReferenceException>(() => service.SendAsync(Request(), Ct));
        delivery.AssertNoDelivery();
    }

    [Fact]
    public async Task MissingSectionAndEmptyRecipientListAreRejectedBeforeSubmission()
    {
        var delivery = new Delivery();
        var service = delivery.Service();
        var empty = new MailRequest([], "subject");
        await AssertDeniedAsync(service, empty, MissingRecipient);
        delivery.Settings.SendGrid = null;
        await AssertDeniedAsync(service, empty, MissingKey);
        delivery.AssertNoDelivery();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t")]
    public async Task MissingKeyTakesPriorityOverAnInvalidFirstRecipient(string? missing)
    {
        var delivery = new Delivery();
        var request = new MailRequest([missing!, Recipient], "subject");
        var service = delivery.Service();
        await AssertDeniedAsync(service, request, MissingRecipient);
        delivery.Settings.SendGrid = new SendGridOptions { ApiKey = missing };
        await AssertDeniedAsync(service, request, MissingKey);
        delivery.AssertNoDelivery();
    }

    [Fact]
    public async Task SubmissionContainsTheCompleteMessageBeforeTheClientReturns()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var reply = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivery = new Delivery(() => reply.Task);
        var request = new MailRequest(
            [" primary ", "omitted@example.invalid"], "  Invoice  ", "<p>Receipt</p>",
            from: " request ", replyTo: " replies ", replyToName: "Reply team",
            bcc: ["b2", "b1"], cc: ["c2", "c1", "c2"],
            attachmentData: new Dictionary<string, byte[]>
            {
                [AttachmentName] = [251, 255, 0, 1],
                ["empty.txt"] = [],
                ["a.txt"] = [0, 65, 10]
            },
            headers: new Dictionary<string, string> { ["X-Private"] = PrivateDetail },
            textBody: "");

        var pending = delivery.Service().SendAsync(request, caller.Token);
        Assert.False(pending.IsCompleted);
        var message = delivery.SingleSubmission(caller.Token);
        Assert.Equal(" request ", message.From.Email);
        Assert.Equal("Provider", message.From.Name);
        Assert.Equal("  Invoice  ", message.Subject);
        var envelope = Assert.Single(message.Personalizations);
        Assert.Equal(" primary ", Assert.Single(envelope.Tos).Email);
        Assert.Equal(["c2", "c1", "c2"], envelope.Ccs.Select(address => address.Email));
        Assert.Equal(["b2", "b1"], envelope.Bccs.Select(address => address.Email));
        Assert.Equal(" replies ", message.ReplyTo.Email);
        Assert.Equal("Reply team", message.ReplyTo.Name);
        Assert.Empty(message.Headers ?? []);
        Assert.Empty(envelope.Headers ?? []);
        Assert.Equal([("text/plain", ""), ("text/html", "<p>Receipt</p>")],
            message.Contents.Select(part => (part.Type, part.Value)));
        Assert.Equal([(AttachmentName, "+/8AAQ=="), ("a.txt", "AEEK")],
            message.Attachments.Select(file => (file.Filename, file.Content)));
        Assert.Empty(request.AttachmentData["empty.txt"]);

        // The SDK owns the optional metadata defaults.
        var reference = new SendGridMessage();
        reference.AddAttachment("sample", "AQ==");
        var defaults = Assert.Single(reference.Attachments);
        Assert.All(message.Attachments, file =>
            Assert.Equal((defaults.Type, defaults.Disposition, defaults.ContentId),
                (file.Type, file.Disposition, file.ContentId)));
        reply.SetResult(new Response(HttpStatusCode.Accepted, null, null));
        await pending;
        Assert.Empty(delivery.Log.Entries);
        Assert.Equal([" primary ", "omitted@example.invalid"], request.To);
        Assert.Equal(PrivateDetail, request.Headers["X-Private"]);
        Assert.Equal(new byte[] { 251, 255, 0, 1 }, request.AttachmentData[AttachmentName]);
    }

    [Fact]
    public async Task TheInstalledProviderOmitsEmptyFilesWithoutChangingTheRequest()
    {
        // Record the behavior of the installed SDK separately from the application.
        var direct = new SendGridMessage();
        direct.AddAttachment("empty.txt", string.Empty);
        Assert.Empty(direct.Attachments ?? []);

        var delivery = new Delivery();
        var request = Request();
        request.AttachmentData.Add("empty.txt", []);
        await delivery.Service().SendAsync(request, Ct);
        var submitted = delivery.SingleSubmission(Ct);
        Assert.Empty(submitted.Attachments ?? []);
        Assert.Empty(request.AttachmentData["empty.txt"]);
        Assert.Empty(delivery.Log.Entries);
    }

    [Fact]
    public async Task ConsecutiveMessagesKeepEmptyValuesAndDoNotShareRecipientsOrContents()
    {
        var delivery = new Delivery();
        delivery.Settings.SendGrid = new SendGridOptions { ApiKey = "unused", From = "" };
        var service = delivery.Service();
        await service.SendAsync(new MailRequest([Recipient], "first", body: "", replyTo: Recipient), Ct);
        delivery.Settings.SendGrid = new SendGridOptions { ApiKey = "unused", From = "provider@example.invalid" };
        await service.SendAsync(new MailRequest(["second"], "", from: "", displayName: "",
            replyTo: " \t", replyToName: "Ignored", textBody: "only text"), Ct);
        await service.SendAsync(new MailRequest(["third"], "no content", displayName: "Explicit"), Ct);

        var messages = delivery.Client.ReceivedCalls()
            .Select(call => Assert.IsType<SendGridMessage>(call.GetArguments()[0])).ToArray();
        Assert.Collection(messages,
            first =>
            {
                Assert.Equal("", first.From.Email);
                Assert.Equal("Common", first.From.Name);
                Assert.Equal(Recipient, first.ReplyTo.Email);
                Assert.Equal([("text/plain", ""), ("text/html", "")],
                    first.Contents.Select(part => (part.Type, part.Value)));
            },
            second =>
            {
                Assert.Equal("", second.Subject);
                Assert.Equal("", second.From.Email);
                Assert.Equal("", second.From.Name);
                Assert.Null(second.ReplyTo);
                Assert.Equal("second", Assert.Single(Assert.Single(second.Personalizations).Tos).Email);
                var part = Assert.Single(second.Contents);
                Assert.Equal(("text/plain", "only text"), (part.Type, part.Value));
            },
            third =>
            {
                Assert.Equal("provider@example.invalid", third.From.Email);
                Assert.Equal("Explicit", third.From.Name);
                Assert.Empty(third.Contents ?? []);
                Assert.Null(third.ReplyTo);
            });
        Assert.Empty(delivery.Log.Entries);
    }

    [Fact]
    public async Task CancellationDuringEnumerationPrecedesEncodingTheNextAttachment()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var files = Substitute.For<IDictionary<string, byte[]>>();
        files.Count.Returns(2);
        files.GetEnumerator().Returns(_ => CancelBeforeSecondFile(stop).GetEnumerator());
        var request = new MailRequest([Recipient], "files", attachmentData: files);
        var delivery = new Delivery();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            delivery.Service().SendAsync(request, stop.Token));
        Assert.Equal(stop.Token, error.CancellationToken);
        delivery.AssertNoDelivery();
    }

    [Fact]
    public async Task InvalidAttachmentDataRemainsACompositionFailure()
    {
        var request = Request();
        request.AttachmentData.Add("bad.bin", null!);
        var delivery = new Delivery();
        await Assert.ThrowsAsync<ArgumentNullException>(() => delivery.Service().SendAsync(request, Ct));
        delivery.AssertNoDelivery();
    }

    [Theory]
    [InlineData(200)]
    [InlineData(299)]
    public async Task SuccessfulResponseIsDisposedUnreadAndCompletesSilently(int status)
    {
        using var body = new ResponseBody();
        var delivery = new Delivery(status, body);
        await delivery.SendAsync();
        body.AssertDisposedUnread();
        delivery.AssertSilentAttempt(Ct);
    }

    [Theory]
    [InlineData(199)]
    [InlineData(300)]
    [InlineData(408)]
    [InlineData(428)]
    [InlineData(430)]
    [InlineData(499)]
    [InlineData(600)]
    public async Task NonRetryableResponseEmitsOnlyTheStructuredRejection(int status)
    {
        using var body = new ResponseBody();
        var delivery = new Delivery(status, body);
        await delivery.AssertRejectedAsync(status.ToString(CultureInfo.InvariantCulture));
        body.AssertDisposedUnread();
    }

    [Theory]
    [InlineData(429, "Temporary SendGrid failure (HTTP 429, TooManyRequests).")]
    [InlineData(500, "Temporary SendGrid failure (HTTP 500, InternalServerError).")]
    [InlineData(599, "Temporary SendGrid failure (HTTP 599, 599).")]
    public async Task RetryableResponseIsDisposedBeforeTheJobFails(int status, string expected)
    {
        using var body = new ResponseBody();
        var delivery = new Delivery(status, body);
        await delivery.AssertFailureAsync(expected);
        body.AssertDisposedUnread();
    }

    [Fact]
    public async Task DisabledErrorLoggingLeavesRejectionSilent()
    {
        var delivery = new Delivery(() => Respond(403));
        delivery.Log.Enabled = false;
        await delivery.SendAsync();
        delivery.AssertSilentAttempt(Ct);
    }

    [Fact]
    public async Task RequestExceptionsWithoutAUsableEnvelopeRetainTheirSpecificRejectionCodes()
    {
        await RejectedAsync(new Provider.BadRequestException(PrivateDetail), "400");
        await RejectedAsync(new Provider.UnauthorizedException(PrivateDetail), "401");
        await RejectedAsync(new Provider.ForbiddenException(PrivateDetail), "403");
        await RejectedAsync(new Provider.NotFoundException(PrivateDetail), "404");
        await RejectedAsync(new Provider.MethodNotAllowedException(PrivateDetail), "405");
        await RejectedAsync(new Provider.PayloadTooLargeException(PrivateDetail), "413");
        await RejectedAsync(new Provider.UnsupportedMediaTypeException(PrivateDetail), "415");
        await RejectedAsync(new Provider.RequestErrorException(PrivateDetail), "4xx");
    }

    [Fact]
    public async Task RetryableSdkFailuresSurfaceSafeJobErrorsEvenWithoutAStatus()
    {
        await FailedAsync(new Provider.TooManyRequestsException(PrivateDetail),
            "Temporary SendGrid failure (HTTP 429, TooManyRequests).");
        await FailedAsync(new Provider.ServerUnavailableException(PrivateDetail),
            "Temporary SendGrid failure (HTTP 500, InternalServerError).");
        await FailedAsync(new Provider.ServiceNotAvailableException(PrivateDetail),
            "Temporary SendGrid failure (HTTP 503, ServiceUnavailable).");
        await FailedAsync(new Provider.SendGridInternalException(PrivateDetail),
            "Temporary SendGrid failure (HTTP 5xx).");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[{\"ErrorHttpStatusCode\":503}]")]
    [InlineData("{\"nested\":{\"ErrorHttpStatusCode\":503}}")]
    [InlineData("{\"errorHttpStatusCode\":503}")]
    [InlineData("{\"ErrorHttpStatusCode\":\"503\"}")]
    [InlineData("{\"ErrorHttpStatusCode\":503.5}")]
    [InlineData("{\"ErrorHttpStatusCode\":503.0}")]
    [InlineData("{\"ErrorHttpStatusCode\":399}")]
    [InlineData("{\"ErrorHttpStatusCode\":600}")]
    [InlineData("{\"ErrorHttpStatusCode\":2147483648}")]
    [InlineData("{\"ErrorHttpStatusCode\":503,\"ErrorHttpStatusCode\":null}")]
    [InlineData("{\"ErrorHttpStatusCode\":503} trailing")]
    public async Task InvalidEnvelopeFallsBackToTheTypedError(string message)
    {
        await RejectedAsync(new Provider.ForbiddenException(message), "403");
    }

    [Fact]
    public async Task LastExactStatusOverridesExceptionFamilyInBothDirections()
    {
        await RejectedAsync(new Provider.ServiceNotAvailableException(
            """{"ErrorHttpStatusCode":599,"ErrorHttpStatusCode":400,"info":"private body"}"""), "400");
        await RejectedAsync(new Provider.TooManyRequestsException("""{"ErrorHttpStatusCode":422}"""), "422");
        await FailedAsync(new Provider.ForbiddenException(
            """{"ErrorHttpStatusCode":400,"ErrorHttpStatusCode":599,"info":"private subject"}"""),
            "Temporary SendGrid failure (HTTP 599, 599).");
        await FailedAsync(new Provider.RequestErrorException("""{"ErrorHttpStatusCode":429}"""),
            "Temporary SendGrid failure (HTTP 429, TooManyRequests).");
    }

    [Fact]
    public async Task TransportStatusesUseTheSameReportingPolicyAsReturnedResponses()
    {
        await RejectedAsync(TransportFailure(HttpStatusCode.MultipleChoices), "300");
        await RejectedAsync(TransportFailure((HttpStatusCode)600), "600");
        await FailedAsync(TransportFailure(HttpStatusCode.BadGateway),
            "Temporary SendGrid failure (HTTP 502, BadGateway).");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(299)]
    public async Task TransportFailureWithoutAnErrorStatusRetainsOnlyTheErrorCategory(int? status)
    {
        var original = TransportFailure((HttpStatusCode?)status);
        var delivery = new Delivery(() => throw original);
        var error = await Assert.ThrowsAsync<HttpRequestException>(delivery.SendAsync);
        Assert.NotSame(original, error);
        Assert.Equal(HttpRequestError.NameResolutionError, error.HttpRequestError);
        Assert.Equal("The SendGrid transport failed.", error.Message);
        Assert.Null(error.StatusCode);
        Assert.Null(error.InnerException);
        delivery.AssertSilentAttempt(Ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClientCancellationReplacesProviderDetailsAndPrefersACanceledCaller(bool stopCaller)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var origin = new CancellationToken(canceled: true);
        var original = new OperationCanceledException(PrivateDetail, new IOException(PrivateDetail), origin);
        var completion = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivery = new Delivery(() => completion.Task);
        var pending = delivery.Service().SendAsync(Request(), caller.Token);
        if (stopCaller)
        {
            await caller.CancelAsync();
        }

        completion.SetException(original);
        var error = await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
        Assert.NotSame(original, error);
        Assert.Equal("SendGrid delivery was canceled.", error.Message);
        Assert.Equal(stopCaller ? caller.Token : origin, error.CancellationToken);
        Assert.Null(error.InnerException);
        delivery.AssertSilentAttempt(caller.Token);
    }

    [Theory]
    [InlineData(202)]
    [InlineData(403)]
    [InlineData(503)]
    public async Task CallerCancellationDuringBodyDisposalPreemptsStatusReporting(int status)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var body = new ResponseBody(caller.Cancel);
        var delivery = new Delivery(status, body);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            delivery.Service().SendAsync(Request(), caller.Token));
        Assert.Equal(caller.Token, error.CancellationToken);
        body.AssertDisposedUnread();
        delivery.AssertSilentAttempt(caller.Token);
    }

    [Fact]
    public async Task CallerCancellationAfterSubmissionPreemptsGenericRequestRejection()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var completion = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivery = new Delivery(() => completion.Task);
        var pending = delivery.Service().SendAsync(Request(), caller.Token);
        await caller.CancelAsync();
        completion.SetException(new Provider.RequestErrorException(PrivateDetail));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(caller.Token, error.CancellationToken);
        delivery.AssertSilentAttempt(caller.Token);
    }

    [Fact]
    public async Task ClientFailureWithoutAStatusStillSurfacesWhenTheCallerHasCanceled()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var completion = new TaskCompletionSource<Response>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivery = new Delivery(() => completion.Task);
        var pending = delivery.Service().SendAsync(Request(), caller.Token);
        await caller.CancelAsync();
        completion.SetException(new Provider.SendGridInternalException(PrivateDetail));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
        Assert.Equal("Temporary SendGrid failure (HTTP 5xx).", error.Message);
        Assert.Null(error.InnerException);
        delivery.AssertSilentAttempt(caller.Token);
    }

    [Fact]
    public async Task DisposalFailureSupersedesTheResponseAndUsesTheClientFailurePolicy()
    {
        using var rejected = new ResponseBody(() => throw new Provider.UnauthorizedException(PrivateDetail));
        var delivery = new Delivery(503, rejected);
        await delivery.AssertRejectedAsync("401");
        rejected.AssertDisposedUnread();

        using var faulty = new ResponseBody(() => throw new IOException(PrivateDetail));
        var other = new Delivery(202, faulty);
        await other.AssertFailureAsync(ClientFailure);
        faulty.AssertDisposedUnread();
    }

    [Fact]
    public async Task UnexpectedFailureWithAStatusLookingMessageIsRedactedWithoutReclassification()
    {
        await FailedAsync(new InvalidOperationException("""{"ErrorHttpStatusCode":400}""", new IOException(PrivateDetail)),
            ClientFailure);
    }

    private static Task RejectedAsync(Exception failure, string expected) =>
        new Delivery(() => Task.FromException<Response>(failure)).AssertRejectedAsync(expected);

    private static Task FailedAsync(Exception failure, string expected) =>
        new Delivery(() => Task.FromException<Response>(failure)).AssertFailureAsync(expected);

    private static HttpRequestException TransportFailure(HttpStatusCode? status) =>
        new(HttpRequestError.NameResolutionError, PrivateDetail, new IOException(PrivateDetail), status);

    private static Task<Response> Respond(int status) =>
        Task.FromResult(new Response((HttpStatusCode)status, null, null));

    private static IEnumerable<KeyValuePair<string, byte[]>> CancelBeforeSecondFile(CancellationTokenSource stop)
    {
        yield return new("valid", [1]);
        stop.Cancel();
        yield return new("invalid", null!);
    }

    private static async Task AssertDeniedAsync(SendGridMailService service, MailRequest request, string message)
    {
        var task = service.SendAsync(request, Ct);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => task);
        Assert.Equal(message, error.Message);
        Assert.Null(error.InnerException);
    }

    private static MailRequest Request() => new([Recipient], "private subject", "private body");

    private sealed class Delivery
    {
        internal ISendGridClient Client { get; } = Substitute.For<ISendGridClient, IDisposable>();
        internal DeliveryLog Log { get; } = new();
        internal MailOptions Settings { get; } = new()
        {
            From = "common@example.invalid",
            DisplayName = "Common",
            SendGrid = new SendGridOptions
            {
                ApiKey = "unused",
                From = "provider@example.invalid",
                DisplayName = "Provider"
            }
        };

        internal Delivery(int status, ResponseBody content)
        {
            var response = new Response((HttpStatusCode)status, content, null);
            Client.SendEmailAsync(Arg.Any<SendGridMessage>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(response));
        }

        internal Delivery(Func<Task<Response>>? submit = null)
        {
            Client.SendEmailAsync(Arg.Any<SendGridMessage>(), Arg.Any<CancellationToken>())
                .Returns(_ => submit?.Invoke() ?? Respond(202));
        }

        internal SendGridMailService Service() => new(Options.Create(Settings), Client, Log);
        internal Task SendAsync() => Service().SendAsync(Request(), Ct);

        internal SendGridMessage SingleSubmission(CancellationToken token)
        {
            var call = Assert.Single(Client.ReceivedCalls());
            Assert.Equal(nameof(ISendGridClient.SendEmailAsync), call.GetMethodInfo().Name);
            var arguments = call.GetArguments();
            Assert.Equal(token, Assert.IsType<CancellationToken>(arguments[1]));
            return Assert.IsType<SendGridMessage>(arguments[0]);
        }

        internal void AssertNoDelivery()
        {
            Assert.Empty(Client.ReceivedCalls());
            Assert.Empty(Log.Entries);
        }

        internal void AssertSilentAttempt(CancellationToken token)
        {
            SingleSubmission(token);
            Assert.Empty(Log.Entries);
        }

        internal async Task AssertFailureAsync(string expected)
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(SendAsync);
            Assert.Equal(expected, error.Message);
            Assert.Null(error.InnerException);
            AssertSilentAttempt(Ct);
        }

        internal async Task AssertRejectedAsync(string status)
        {
            await SendAsync();
            SingleSubmission(Ct);
            var entry = Assert.Single(Log.Entries);
            Assert.Equal(LogLevel.Error, entry.Level);
            Assert.Equal(1, entry.Event.Id);
            Assert.Equal("SendGridRejected", entry.Event.Name);
            Assert.Null(entry.Error);
            Assert.Equal($"SendGrid rejected the message with HTTP status {status}.", entry.Message);
            var state = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(entry.State);
            var fields = state.ToDictionary(field => field.Key, field => field.Value, StringComparer.Ordinal);
            Assert.Equal(["StatusCode", "{OriginalFormat}"], fields.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(status, Assert.IsType<string>(fields["StatusCode"]));
            Assert.Equal("SendGrid rejected the message with HTTP status {StatusCode}.", fields["{OriginalFormat}"]);
        }
    }

    private sealed record Entry(LogLevel Level, EventId Event, object? State, Exception? Error, string Message);

    private sealed class DeliveryLog : ILogger<SendGridMailService>
    {
        internal List<Entry> Entries { get; } = [];
        internal bool Enabled { get; set; } = true;
        public bool IsEnabled(LogLevel logLevel) => Enabled;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add(new Entry(logLevel, eventId, state, exception, formatter(state, exception)));
    }

    private sealed class ResponseBody(Action? onDispose = null) : HttpContent
    {
        private int _disposals;
        private bool _read;

        internal void AssertDisposedUnread()
        {
            Assert.False(_read);
            Assert.Equal(1, _disposals);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            _read = true;
            return Task.CompletedTask;
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing)
            {
                return;
            }

            _disposals++;
            if (_disposals == 1)
            {
                onDispose?.Invoke();
            }
        }
    }
}
