using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

// The runtime meter is shared by all workers in this process.
[CollectionDefinition(DisableParallelization = true)]
public sealed class AuditDeliveryCollection;

[Collection<AuditDeliveryCollection>]
public sealed class AuditDeliveryTests
{
    private const string FailureDetail = "synthetic-storage-detail";
    private const string Tenant = "synthetic-north";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(2, false, 4L, 0L)]
    [InlineData(3, false, 2L, 2L)]
    [InlineData(3, true, 2L, 0L)]
    public async Task Security_precedes_ordinary_work_and_each_failed_attempt_is_counted(
        int failures, bool rejectFallback, long flushed, long deadLettered)
    {
        var queue = Publisher();
        var first = await EnqueueAsync(queue, AuditEventType.Activity);
        var urgent = await EnqueueAsync(queue, AuditEventType.Security);
        var last = await EnqueueAsync(queue, AuditEventType.Exception);
        var nextUrgent = await EnqueueAsync(queue, AuditEventType.Security);
        var log = new AuditTestLog<AuditBackgroundWorker>();
        var writes = new Destinations(failures, rejectFallback, last);
        using var worker = new AuditBackgroundWorker(queue, writes, writes, log, batchSize: 2, flushIntervalMs: 60_000);
        var counts = new ConcurrentQueue<(string Name, long Value, int Attempt)>();
        var durations = new ConcurrentQueue<double>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = static (instrument, target) =>
        {
            if (instrument.Meter.Name == AuditingTelemetry.MeterName)
            {
                target.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var attempt = tags.Length == 1 && tags[0].Key == "attempt" && tags[0].Value is int number ? number : 0;
            counts.Enqueue((instrument.Name, value, attempt));
        });
        listener.SetMeasurementEventCallback<double>((instrument, value, _, _) =>
        {
            if (instrument.Name == "ghayl.audit.flush.duration")
            {
                durations.Enqueue(value);
            }
        });
        listener.Start();

        await DeliverUntilAsync(worker, writes.Completed.Task);

        var calls = writes.Calls.ToArray();
        var expectedFallback = failures == 3 ? new[] { false, false, false, true, false } : new[] { false, false, false, false };
        Assert.Equal(expectedFallback, calls.Select(call => call.Fallback));
        Assert.Equal([urgent, nextUrgent], calls[0].Batch.Select(item => item.Id));
        Assert.All(calls[..^1], call => Assert.Same(calls[0].Batch, call.Batch));
        Assert.Equal([first, last], calls[^1].Batch.Select(item => item.Id));
        Assert.True(calls[0].Token.CanBeCanceled);
        Assert.All(calls, call => Assert.Equal(calls[0].Token, call.Token));
        var rejected = counts.Where(sample => sample.Name == "ghayl.audit.flush_failed").ToArray();
        Assert.Equal(Enumerable.Range(1, failures), rejected.Select(sample => sample.Attempt));
        Assert.All(rejected, sample => Assert.Equal(1L, sample.Value));
        Assert.Equal(flushed, counts.Where(sample => sample.Name == "ghayl.audit.flushed").Sum(sample => sample.Value));
        Assert.Equal(deadLettered, counts.Where(sample => sample.Name == "ghayl.audit.dead_lettered").Sum(sample => sample.Value));
        Assert.Collection(durations, VerifyDuration, VerifyDuration);
        Assert.Collection(log.At(LogLevel.Warning), entry => Assert.True(entry.HasNumber(1)), entry => Assert.True(entry.HasNumber(2)));
        log.AssertSafe(Tenant, FailureDetail);
    }

    [Fact]
    public async Task Stopping_a_partial_flush_cancels_the_write_without_retry_or_fallback()
    {
        var queue = Publisher();
        var id = await EnqueueAsync(queue, AuditEventType.Activity);
        var blocked = new BlockedWrite();
        var log = new AuditTestLog<AuditBackgroundWorker>();
        using var worker = new AuditBackgroundWorker(queue, blocked, blocked, log, batchSize: 2, flushIntervalMs: 0);
        await DeliverUntilAsync(worker, blocked.Entered.Task);

        Assert.Equal(id, Assert.Single(Assert.Single(blocked.Calls)).Id);
        Assert.True(blocked.WriteToken.IsCancellationRequested);
        Assert.Empty(log.At(LogLevel.Warning));
        Assert.Empty(log.At(LogLevel.Error));
        Assert.Empty(log.At(LogLevel.Critical));
    }

    private static void VerifyDuration(double value) => Assert.True(double.IsFinite(value) && value >= 0);

    private static ChannelAuditPublisher Publisher() =>
        new(new HttpContextAccessor(), new StaticMultiTenantContextAccessor<AppTenantInfo>(new(Tenant, Tenant)),
            TimeProvider.System, capacity: 4, securityCapacity: 4);

    private static async Task<Guid> EnqueueAsync(ChannelAuditPublisher queue, AuditEventType kind)
    {
        var id = Guid.NewGuid();
        await queue.PublishAsync(new AuditEnvelope(id, DateTime.UnixEpoch, DateTime.UnixEpoch, kind,
            AuditSeverity.Information, Tenant, null, null, null, null, null, null, null, AuditTag.None, new object()), Token);
        return id;
    }

    private static async Task DeliverUntilAsync(AuditBackgroundWorker worker, Task signal)
    {
        await worker.StartAsync(Token);
        try
        {
            await signal.WaitAsync(Limit, Token);
        }
        finally
        {
            await worker.StopAsync(Token).WaitAsync(Limit, Token);
        }
    }

    private sealed class Destinations(int failures, bool rejectFallback, Guid last) : IAuditSink, IAuditDlqSink
    {
        internal List<(bool Fallback, IReadOnlyList<AuditEnvelope> Batch, CancellationToken Token)> Calls { get; } = [];
        internal TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task IAuditSink.WriteAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
        {
            Calls.Add((false, batch, ct));
            if (Calls.Count <= failures)
            {
                return Task.FromException(new IOException(FailureDetail));
            }

            if (batch.Any(item => item.Id == last))
            {
                Completed.TrySetResult();
            }

            return Task.CompletedTask;
        }

        Task IAuditDlqSink.WriteAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
        {
            Calls.Add((true, batch, ct));
            return rejectFallback ? Task.FromException(new IOException(FailureDetail)) : Task.CompletedTask;
        }
    }

    private sealed class BlockedWrite : IAuditSink, IAuditDlqSink
    {
        internal List<IReadOnlyList<AuditEnvelope>> Calls { get; } = [];
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal CancellationToken WriteToken { get; private set; }

        public Task WriteAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
        {
            Calls.Add(batch);
            WriteToken = ct;
            Entered.TrySetResult();
            return Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }
    }
}
