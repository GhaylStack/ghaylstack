using System.Globalization;
using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Web.Exceptions;
using Framework.Tests.Localization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Framework.Tests.Web;

public sealed class GlobalExceptionHandlerLogLevelTests
{
    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Expected_client_responses_are_warnings(HttpStatusCode status)
    {
        var logger = new RecordingLogger();
        var context = NewContext();
        using var responseBody = context.Response.Body;

        var handler = NewHandler(logger);
        await handler.TryHandleAsync(
            context, new CustomException("Expected rejection.", [], status), CancellationToken.None);

        context.Response.StatusCode.ShouldBe((int)status);
        logger.Levels.Count.ShouldBe(1);
        logger.Levels[0].ShouldBe(LogLevel.Warning);
    }

    [Fact]
    public async Task Unexpected_server_exception_stays_an_error()
    {
        var logger = new RecordingLogger();
        var context = NewContext();
        using var responseBody = context.Response.Body;

        await NewHandler(logger).TryHandleAsync(
            context, new InvalidOperationException("unexpected failure"), CancellationToken.None);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        logger.Levels.Count.ShouldBe(1);
        logger.Levels[0].ShouldBe(LogLevel.Error);
    }

    [Fact]
    public async Task Logs_route_template_without_request_values_or_exception_message()
    {
        var sink = new RecordingSink();
        using var serilog = new LoggerConfiguration().Enrich.FromLogContext().WriteTo.Sink(sink).CreateLogger();
        using var factory = LoggerFactory.Create(builder => builder.AddSerilog(serilog));
        var logger = factory.CreateLogger<GlobalExceptionHandler>();
        var context = NewContext();
        using var responseBody = context.Response.Body;
        context.Request.Path = "/test/synthetic-path-value";
        context.Request.Headers["X-Correlation-ID"] = "synthetic-correlation-value";
        context.TraceIdentifier = "server-trace-id";
        var exception = new InvalidOperationException("synthetic-exception-value");
        context.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature
        {
            Error = exception,
            Endpoint = new RouteEndpoint(
                _ => Task.CompletedTask, RoutePatternFactory.Parse("/test/{value}"), 0,
                EndpointMetadataCollection.Empty, "Test route"),
        });

        await NewHandler(logger).TryHandleAsync(context, exception, CancellationToken.None);

        var entry = sink.Events.Single();
        entry.Level.ShouldBe(LogEventLevel.Error);
        entry.Exception.ShouldBeNull();
        var recorded = entry.RenderMessage(CultureInfo.InvariantCulture) + string.Join(' ', entry.Properties.Values);
        recorded.ShouldContain("/test/{value}");
        recorded.ShouldNotContain("synthetic-path-value");
        recorded.ShouldNotContain("synthetic-exception-value");
        recorded.ShouldNotContain("synthetic-correlation-value");
        recorded.ShouldContain("server-trace-id");
    }

    [Theory]
    [InlineData(true, "/files/{id}")]
    [InlineData(false, "/fallback/{code}")]
    public async Task RouteDiagnosticsPreferTheFailedEndpointAndNeverUseRawInput(bool captured, string expected)
    {
        static RouteEndpoint Route(string template) =>
            new(_ => Task.CompletedTask, RoutePatternFactory.Parse(template), 0, EndpointMetadataCollection.Empty, null);

        var context = NewContext();
        using var body = context.Response.Body;
        context.Request.Path = "/files/private-object-name";
        context.SetEndpoint(Route("/fallback/{code}"));
        var failure = new InvalidOperationException("private-server-message");
        if (captured)
        {
            context.Features.Set<IExceptionHandlerFeature>(new ExceptionHandlerFeature
            {
                Error = failure,
                Endpoint = Route("/files/{id}")
            });
        }

        var recorder = new RecordingLogger();
        await NewHandler(recorder).TryHandleAsync(context, failure, TestContext.Current.CancellationToken);
        var record = Assert.Single(recorder.Messages);
        Assert.Contains(expected, record, StringComparison.Ordinal);
        Assert.DoesNotContain("private-", record, StringComparison.Ordinal);
        if (captured)
        {
            Assert.DoesNotContain("/fallback/", record, StringComparison.Ordinal);
        }
    }

    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/identity/token/refresh";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static GlobalExceptionHandler NewHandler(ILogger<GlobalExceptionHandler> logger)
    {
        return new GlobalExceptionHandler(
            logger, SharedResourcesLocalizerFactory.Create(),
            SharedResourcesLocalizerFactory.CreateFactory());
    }

    private sealed class RecordingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private sealed class RecordingLogger : ILogger<GlobalExceptionHandler>
    {
        public List<LogLevel> Levels { get; } = [];
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Messages.Add(formatter(state, exception));
        }
    }
}
