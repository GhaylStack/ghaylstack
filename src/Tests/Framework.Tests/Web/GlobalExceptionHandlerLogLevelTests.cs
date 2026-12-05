using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Web.Exceptions;
using Framework.Tests.Localization;
using Microsoft.AspNetCore.Http;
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

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
        }
    }
}
