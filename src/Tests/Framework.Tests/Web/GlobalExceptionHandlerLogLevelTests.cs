using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Web.Exceptions;
using Framework.Tests.Localization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Logging;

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
        var logger = new RecordingLogger();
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

        logger.Messages.Count.ShouldBe(1);
        logger.Messages[0].ShouldContain("/test/{value}");
        logger.Messages[0].ShouldNotContain("synthetic-path-value");
        logger.Messages[0].ShouldNotContain("synthetic-exception-value");
        logger.Messages[0].ShouldNotContain("synthetic-correlation-value");
        logger.Messages[0].ShouldContain("server-trace-id");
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
