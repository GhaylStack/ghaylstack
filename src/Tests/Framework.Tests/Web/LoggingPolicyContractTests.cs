using Framework.Tests.Acceptance;
using GhaylStack.Framework.Web.Observability.Logging.Serilog;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Context;
using Serilog.Core;
using Serilog.Events;
using LoggingPolicy = GhaylStack.Framework.Web.Observability.Logging.Serilog.Extensions;

namespace Framework.Tests.Web;

// The host manages Serilog's process-wide logger. Serialize it with the network observer.
[Collection<HttpTelemetryScope>]
public sealed class LoggingPolicyContractTests
{
    [Fact]
    public void RegistrationChecksTheBuilderAndKeepsOneOfEachRequestSingleton()
    {
        Assert.Throws<ArgumentNullException>("builder", () => LoggingPolicy.AddGhaylLogging(null!));
        var builder = HttpTelemetryHost.Empty();
        using var configuration = builder.Configuration;
        Assert.Same(builder, builder.AddGhaylLogging());
        Assert.Same(builder, builder.AddGhaylLogging());

        foreach (var type in new[] { typeof(IHttpContextAccessor), typeof(HttpRequestContextEnricher) })
        {
            var descriptor = Assert.Single(builder.Services, service => service.ServiceType == type);
            Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
        }
    }

    [Theory]
    [InlineData("Microsoft", LogEventLevel.Warning)]
    [InlineData("Microsoft.AspNetCore.Routing", LogEventLevel.Warning)]
    [InlineData("Microsoft.Hosting.Lifetime", LogEventLevel.Information)]
    [InlineData("Microsoft.Hosting.Lifetime.Worker", LogEventLevel.Information)]
    [InlineData("Microsoft.Hosting.LifetimeEvents", LogEventLevel.Warning)]
    [InlineData("Microsoft.EntityFrameworkCore", LogEventLevel.Error)]
    [InlineData("Microsoft.EntityFrameworkCore.Database", LogEventLevel.Error)]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Debug)]
    [InlineData("Hangfire", LogEventLevel.Warning)]
    [InlineData("Hangfire.Server", LogEventLevel.Warning)]
    [InlineData("HangfireJobs", LogEventLevel.Verbose)]
    [InlineData("Finbuckle.MultiTenant", LogEventLevel.Warning)]
    [InlineData("Finbuckle.MultiTenant.Store", LogEventLevel.Warning)]
    [InlineData("Finbuckle.MultiTenantExtra", LogEventLevel.Verbose)]
    [InlineData("Application.Worker", LogEventLevel.Verbose)]
    public void CategoryThresholdsUseTheMostSpecificDottedPrefix(string category, LogEventLevel minimum)
    {
        var events = Capture(factory =>
        {
            var logger = factory.CreateLogger(category);
            logger.LogTrace("Trace probe");
            logger.LogDebug("Debug probe");
            logger.LogInformation("Information probe");
            logger.LogWarning("Warning probe");
            logger.LogError("Error probe");
            logger.LogCritical("Critical probe");
        });

        Assert.Equal(Enum.GetValues<LogEventLevel>().Where(level => level >= minimum),
            events.Select(entry => entry.Level));
        Assert.All(events, entry => Assert.Equal(category, Scalar(entry, "SourceContext")));
    }

    [Fact]
    public void FiltersSuppressDiagnosticDuplicatesAndUnsafeTextButKeepSafeNeighbors()
    {
        const string diagnostics = "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware";
        var events = Capture(factory =>
        {
            factory.CreateLogger(diagnostics).LogError("Duplicate");
            factory.CreateLogger(diagnostics + ".Worker").LogError("Child duplicate");
            var logger = factory.CreateLogger(diagnostics + "Observer");
            logger.LogError("Unsafe /grants/example");
            logger.LogError(new InvalidOperationException("Unsafe /grant/example"), "Unsafe exception");
            logger.LogError("Safe diagnostic");
        });

        Assert.Equal("Safe diagnostic", Assert.Single(events).MessageTemplate.Text);
    }

    [Fact]
    public void HostCombinesServiceEnrichmentAndLogContextWithRequestAndPropertyPrivacy()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/items/example";
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(context);
        var events = Capture(factory =>
        {
            using var scope = LogContext.PushProperty("Batch", "dispatch");
            using var identity = LogContext.PushProperty("OperatorId", "synthetic");
            var logger = factory.CreateLogger("Application.Worker");
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.LogInformation("Processing {Operation} {UserAgent} {Email} {Detail}",
                    "sync", "client", "synthetic", "/grant/example");
            }
        }, services =>
        {
            services.AddSingleton(accessor);
            services.AddSingleton<ILogEventEnricher>(new ServiceEnricher());
        });

        var entry = Assert.Single(events);
        Assert.Equal("registered", Scalar(entry, "Marker"));
        Assert.Equal("dispatch", Scalar(entry, "Batch"));
        Assert.Equal("[redacted]", Scalar(entry, "OperatorId"));
        Assert.Equal("sync", Scalar(entry, "Operation"));
        Assert.Equal("POST", Scalar(entry, "RequestMethod"));
        Assert.Equal("[redacted]", Scalar(entry, "RequestPath"));
        Assert.DoesNotContain("UserAgent", entry.Properties.Keys);
        Assert.DoesNotContain("Email", entry.Properties.Keys);
        Assert.Equal("[redacted]", Scalar(entry, "Detail"));
    }

    [Fact]
    public void HeadersTrimBothSidesPreserveValueDelimitersAndUseTheLastValidDuplicate()
    {
        var headers = LoggingPolicy.Headers(
            " X-Route = first ,X-Count=7, x-ROUTE = a b=c== , X-Route= ,!#$%&'*+-.^_`|~9=ok");

        Assert.Equal(3, headers.Count);
        Assert.Equal("a b=c==", headers["X-ROUTE"]);
        Assert.Equal("7", headers["x-count"]);
        Assert.Equal("ok", headers["!#$%&'*+-.^_`|~9"]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(", ,missing,=value,  =empty-name,empty-value=  ")]
    [InlineData("bad name=value,bad:name=value,bad/name=value")]
    [InlineData("hOsT=example.invalid, CONTENT-length =9,transfer-ENCODING=chunked")]
    [InlineData("one=bad\r\nline,two=bad\tvalue,three=\u007f,four=\u00e9")]
    public void HeadersIgnoreMalformedRestrictedAndNonPrintableFields(string? input)
    {
        Assert.Empty(LoggingPolicy.Headers(input));
    }

    private static string Scalar(LogEvent entry, string name) =>
        Assert.IsType<string>(Assert.IsType<ScalarValue>(entry.Properties[name]).Value);

    private static List<LogEvent> Capture(Action<ILoggerFactory> write, Action<IServiceCollection>? configure = null)
    {
        using var traffic = new HttpTelemetryTraffic();
        var builder = HttpTelemetryHost.Empty();
        builder.Configuration["OpenTelemetryOptions:Enabled"] = "false";
        builder.Configuration["OpenTelemetryOptions:Exporter:Otlp:Enabled"] = "false";
        builder.Configuration["Serilog:MinimumLevel:Default"] = "Verbose";
        const string overrides = "Serilog:MinimumLevel:Override:";
        builder.Configuration[overrides + "Microsoft"] = "Fatal";
        builder.Configuration[overrides + "Hangfire"] = "Debug";
        builder.Configuration[overrides + "Microsoft.EntityFrameworkCore.Database.Command"] = "Debug";
        var sink = new RecordingSink();
        builder.Services.AddSingleton<ILogEventSink>(sink);
        configure?.Invoke(builder.Services);

        // Never hand a previous bootstrap logger to a host that could reload or dispose it.
        var previous = Log.Logger;
        using var isolated = new LoggerConfiguration().CreateLogger();
        try
        {
            Log.Logger = isolated;
            builder.AddGhaylLogging();
            using var host = builder.Build();
            write(host.Services.GetRequiredService<ILoggerFactory>());
        }
        finally
        {
            Log.Logger = previous;
        }

        traffic.AssertNoRequests();
        return sink.Events;
    }

    private sealed class RecordingSink : ILogEventSink
    {
        internal List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    private sealed class ServiceEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Marker", "registered"));
    }
}
