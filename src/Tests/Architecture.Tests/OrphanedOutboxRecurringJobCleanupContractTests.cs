using Hangfire;
using Hangfire.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Reflection;
using Xunit;

namespace Architecture.Tests;

public sealed class OrphanedOutboxRecurringJobCleanupContractTests
{
    private const string First = "zeta-outbox-dispatcher";
    private const string Second = "alpha-outbox-dispatcher";
    private const string Bare = "-outbox-dispatcher";
    private const string Read = "read recurring-jobs";
    private const string Marker = "synthetic-provider-diagnostic";
    private static readonly Type Worker = Assembly.Load("GhaylStack.Api")
        .GetType("GhaylStack.Api.OrphanedOutboxRecurringJobCleanupService", throwOnError: true)!;

    [Fact]
    public async Task ShutdownDuringStartupDoesNotAccessTheScheduler()
    {
        await CheckAsync([], cancelAt: "startup");
    }

    [Fact]
    public async Task AStartupPassUsesOnlyIdentifiersAndClosesEveryAcquiredConnection()
    {
        // Each isolated host has a real ten-second grace period. Let them elapse together.
        await Task.WhenAll(
            CheckAsync(["open", Read, First, "Warning", Bare, "Warning", Second, "Warning", "close"],
                ids: ["outbox-dispatcher", First, "x-OUTBOX-dispatcher", Bare,
                    "x-outbox-dispatcher ", "x-outbox-dispatcher-next", Second, "unrelated"]),
            CheckAsync(["open", Read, "close"], ids: []),
            CheckAsync(["open", "Debug"], failAt: "open", error: new TimeoutException(Marker), category: "timeout"),
            CheckAsync(["open", Read, "close", "Debug"], failAt: Read,
                error: new InvalidOperationException(Marker, new TimeoutException(Marker)), category: "provider"),
            CheckAsync(["open", Read, First, "Warning", Second, "close", "Debug"],
                failAt: Second, error: new InvalidOperationException(Marker), category: "provider"),
            CheckAsync(["open", Read, "close", "Debug"], ids: [], failAt: "close",
                error: new TimeoutException(Marker), category: "timeout"),
            CheckAsync(["open", Read, "close"], failAt: Read, error: new TimeoutException(Marker), debug: false),
            CheckAsync(["open", "close"], cancelAt: "open"),
            CheckAsync(["open", Read, "close"], ids: [], cancelAt: Read),
            CheckAsync(["open", Read, First, "Warning", "close"], cancelAt: First),
            CheckAsync(["open", Read, First, "Warning", "close"], ids: [First], cancelAt: "Warning"),
            CheckAsync(["open", Read, "close"], failAt: Read, error: new OperationCanceledException(Marker)),
            CheckAsync(["open", Read, First, "close"], cancelAt: First, failAt: First, error: new TimeoutException(Marker)));
    }

    private static async Task CheckAsync(string[] expected, string[]? ids = null, string? cancelAt = null,
        string? failAt = null, Exception? error = null, string? category = null, bool debug = true)
    {
        var token = TestContext.Current.CancellationToken;
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(token);
        var trace = new List<string>();
        var timer = new Stopwatch();
        void Record(string step)
        {
            trace.Add(step);
            if (step == "open")
            {
                timer.Stop();
            }
            if (step == cancelAt)
            {
                shutdown.Cancel();
            }
            if (step == failAt && error is not null)
            {
                throw error;
            }
        }

        var manager = SchedulerCallProbe.Observe<IRecurringJobManager>((method, args) =>
        {
            Record(method == nameof(IRecurringJobManager.RemoveIfExists) ? (string)args[0]! : method);
            return null;
        });
        using var log = new Capture(Record);
        using var services = new ServiceCollection()
            .AddLogging(builder => builder.SetMinimumLevel(debug ? LogLevel.Debug : LogLevel.Warning).AddProvider(log))
            .AddSingleton<JobStorage>(new Storage(Record, (ids ?? [First, Second, Bare]).ToHashSet(StringComparer.Ordinal)))
            .AddSingleton(manager)
            .AddSingleton(typeof(IHostedService), Worker)
            .BuildServiceProvider(validateScopes: true);
        var worker = Assert.IsAssignableFrom<BackgroundService>(services.GetRequiredService<IHostedService>());
        timer.Start();
        await worker.StartAsync(shutdown.Token);
        var limit = TimeSpan.FromSeconds(35);
        if (cancelAt == "startup")
        {
            await worker.StopAsync(token).WaitAsync(limit, token);
        }

        var execution = worker.ExecuteTask!;
        if (cancelAt is not null || error is OperationCanceledException)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution.WaitAsync(limit, token));
            Assert.True(execution.IsCanceled);
        }
        else
        {
            await execution.WaitAsync(limit, token);
        }

        Assert.Equal(expected, trace);
        if (cancelAt != "startup")
        {
            Assert.True(timer.Elapsed >= TimeSpan.FromSeconds(9.5), "Storage was contacted during the grace period.");
        }
        log.Check(category);
    }

    private sealed class Storage(Action<string> record, HashSet<string> ids) : JobStorage
    {
        public override IMonitoringApi GetMonitoringApi() => throw new InvalidOperationException("Unexpected monitoring call.");

        public override IStorageConnection GetConnection()
        {
            record("open");
            return SchedulerCallProbe.Observe<IStorageConnection>((method, args) =>
            {
                if (method == nameof(IStorageConnection.GetAllItemsFromSet))
                {
                    record($"read {args[0]}");
                    return ids;
                }
                record(method == nameof(IDisposable.Dispose) ? "close" : method);
                return null;
            });
        }
    }

    private sealed class Capture(Action<string> record) : ILoggerProvider, ILogger
    {
        private readonly List<Entry> _events = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;
        public void Dispose() => _events.Clear();

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToArray() ?? [];
            _events.Add(new Entry(logLevel, eventId, formatter(state, exception), exception, fields));
            record(logLevel.ToString());
        }

        internal void Check(string? category)
        {
            foreach (var entry in _events)
            {
                Assert.Null(entry.Exception);
                foreach (var value in entry.Fields.Select(pair => pair.Value).Append(entry.Message))
                {
                    var text = Assert.IsType<string>(value);
                    Assert.DoesNotContain(Marker, text, StringComparison.Ordinal);
                    Assert.DoesNotContain(Bare, text, StringComparison.Ordinal);
                }
                if (entry.Level == LogLevel.Warning)
                {
                    Assert.Equal("Removed an obsolete recurring outbox dispatcher.", entry.Message);
                    Assert.Equal("{OriginalFormat}", Assert.Single(entry.Fields).Key);
                }
                else
                {
                    Assert.Equal(LogLevel.Debug, entry.Level);
                    Assert.Equal(2104, entry.Id.Id);
                    Assert.Equal("ReportFailure", entry.Id.Name);
                    var field = Assert.Single(entry.Fields, pair => pair.Key != "{OriginalFormat}");
                    Assert.Equal("FailureCategory", field.Key);
                    Assert.Equal(category, Assert.IsType<string>(field.Value));
                }
            }
        }

        private sealed record Entry(LogLevel Level, EventId Id, string Message, Exception? Exception,
            KeyValuePair<string, object?>[] Fields);
    }
}

// DispatchProxy needs a non-sealed base with a public parameterless constructor.
public class SchedulerCallProbe : DispatchProxy
{
    private Func<string, object?[], object?>? _observe;

    internal static T Observe<T>(Func<string, object?[], object?> observe) where T : class
    {
        var proxy = Create<T, SchedulerCallProbe>();
        ((SchedulerCallProbe)(object)proxy)._observe = observe;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return _observe!(targetMethod.Name, args ?? []);
    }
}
