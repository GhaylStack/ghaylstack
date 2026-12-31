using System.Text.Json;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Tests.Auditing.Acceptance;

// Run in a fresh process. Audit exposes no getter for pre-existing enrichers.
[CollectionDefinition("Audit525", DisableParallelization = true)]
[Collection("Audit525")]
[Trait("Surface", "PublicAudit")]
public sealed class AuditScopeContractTests
{
    [Fact]
    [Trait("Contract", "525-E01")]
    public async Task UnconfiguredPublisherHasAnEmptyScopeAndAcceptsAWrittenEvent()
    {
        var scope = Audit.Publisher.CurrentScope;
        Assert.All(TextFields(scope), value => Assert.Null(value));
        Assert.Equal(AuditTag.None, scope.Tags);

        await Audit.ForSecurity(SecurityAction.LoginSucceeded).WriteAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(Audit.Serializer.SerializePayload(new { Result = "accepted" }));
        Assert.Equal("accepted", Assert.Single(document.RootElement.EnumerateObject()).Value.GetString());
    }

    [Fact]
    [Trait("Contract", "525-E01")]
    public Task ConfigurationRejectsNullAtomicallyAndOnlyRetainsTheSerializerOnReplacement() =>
        AuditTestHost.PreservingDefaultsAsync(async () =>
        {
            var first = new RecordingPublisher();
            var serializer = new SystemTextJsonAuditSerializer();
            var enriched = new List<IAuditEvent>();
            Audit.Configure(first, serializer, [new Enricher(enriched.Add)]);
            Assert.Same(first, Audit.Publisher);
            Assert.Same(serializer, Audit.Serializer);

            Assert.Throws<ArgumentNullException>("publisher", () =>
                Audit.Configure(null!, new SystemTextJsonAuditSerializer(), []));
            Assert.Same(first, Audit.Publisher);
            Assert.Same(serializer, Audit.Serializer);
            await WriteLoginAsync(TestContext.Current.CancellationToken);
            Assert.Same(Assert.Single(first.Events), Assert.Single(enriched));

            var replacement = new RecordingPublisher();
            Audit.Configure(replacement);
            Assert.Same(replacement, Audit.Publisher);
            Assert.Same(serializer, Audit.Serializer);
            await WriteLoginAsync(TestContext.Current.CancellationToken);
            Assert.Single(replacement.Events);
            Assert.Same(Assert.Single(first.Events), Assert.Single(enriched));
        });

    [Fact]
    [Trait("Contract", "525-E02")]
    public Task ChangesDuringEnrichmentOnlyAffectTheNextWrite() =>
        AuditTestHost.PreservingDefaultsAsync(async () =>
        {
            using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var order = new List<string>();
            var observed = new List<IAuditEvent>();
            var initial = new RecordingPublisher((_, _) =>
            {
                order.Add("initial publisher");
                return ValueTask.CompletedTask;
            });
            var replacement = new RecordingPublisher((_, _) =>
            {
                order.Add("replacement publisher");
                return ValueTask.CompletedTask;
            });
            var next = new Enricher(item =>
            {
                order.Add("replacement enricher");
                observed.Add(item);
            });
            var callbacks = new List<IAuditEnricher>
            {
                new Enricher(item =>
                {
                    order.Add("first");
                    observed.Add(item);
                    Audit.Configure(replacement, enrichers: [next]);
                }),
                new Enricher(item =>
                {
                    order.Add("second");
                    observed.Add(item);
                }),
            };

            Audit.Configure(initial, enrichers: callbacks);
            callbacks.Clear();
            await WriteLoginAsync(source.Token);
            Assert.Equal(["first", "second", "initial publisher"], order);
            var firstEvent = Assert.Single(initial.Events);
            Assert.Equal(source.Token, Assert.Single(initial.Tokens));
            Assert.Collection(observed, item => Assert.Same(firstEvent, item), item => Assert.Same(firstEvent, item));
            Assert.Empty(replacement.Events);

            order.Clear();
            observed.Clear();
            await WriteLoginAsync(source.Token);
            Assert.Equal(["replacement enricher", "replacement publisher"], order);
            Assert.Same(firstEvent, Assert.Single(initial.Events));
            Assert.Same(Assert.Single(replacement.Events), Assert.Single(observed));
            Assert.Equal(source.Token, Assert.Single(replacement.Tokens));
        });

    [Fact]
    [Trait("Contract", "525-E02")]
    public Task EnrichmentFailurePreventsPublication() =>
        AuditTestHost.PreservingDefaultsAsync(async () =>
        {
            var publisher = new RecordingPublisher();
            var failure = new InvalidOperationException("Enrichment failed");
            Audit.Configure(publisher, enrichers: [new Enricher(_ => throw failure)]);

            var caught = await Assert.ThrowsAsync<InvalidOperationException>(
                () => WriteLoginAsync(TestContext.Current.CancellationToken).AsTask());
            Assert.Same(failure, caught);
            Assert.Empty(publisher.Events);
        });

    [Fact]
    [Trait("Contract", "525-E02")]
    public Task PublisherFaultReachesTheCaller() =>
        AuditTestHost.PreservingDefaultsAsync(async () =>
        {
            var failure = new IOException("Publication failed");
            var publisher = new RecordingPublisher((_, _) => ValueTask.FromException(failure));
            Audit.Configure(publisher);
            var caught = await Assert.ThrowsAsync<IOException>(
                () => WriteLoginAsync(TestContext.Current.CancellationToken).AsTask());
            Assert.Same(failure, caught);
            Assert.Single(publisher.Events);
        });

    [Fact]
    [Trait("Contract", "525-E02")]
    public Task CancellationInsidePublicationReachesTheCallerWithTheOriginalToken() =>
        AuditTestHost.PreservingDefaultsAsync(async () =>
        {
            using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var publisher = new RecordingPublisher(async (_, token) =>
            {
                await source.CancelAsync();
                token.ThrowIfCancellationRequested();
            });
            Audit.Configure(publisher);
            var caught = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WriteLoginAsync(source.Token).AsTask());
            Assert.Equal(source.Token, Assert.Single(publisher.Tokens));
            Assert.Equal(source.Token, caught.CancellationToken);
        });

    [Fact]
    [Trait("Contract", "525-E03")]
    public void TagAdditionAndPropertyReplacementLeaveEarlierScopesUnchanged()
    {
        var original = new DefaultAuditScope(
            "tenant", "user", "display", "trace", "span", "correlation", "request", "source", AuditTag.Sampled);
        string?[] initial = ["tenant", "user", "display", "trace", "span", "correlation", "request", "source"];
        var added = original.WithTags(AuditTag.Authentication | AuditTag.Authorization).WithTags(AuditTag.Authentication);
        var unchanged = added.WithProperties(
            tenantId: null, userId: null, userName: null, traceId: null, spanId: null,
            correlationId: null, requestId: null, source: null, tags: null);
        var replaced = unchanged.WithProperties(
            tenantId: "a", userId: "b", userName: "c", traceId: "d", spanId: "e",
            correlationId: "f", requestId: "g", source: "h", tags: AuditTag.HealthCheck);
        var partial = replaced.WithProperties(userName: string.Empty, spanId: null, requestId: "other", tags: AuditTag.None);

        Assert.Equal(initial, TextFields(original));
        Assert.Equal(AuditTag.Sampled, original.Tags);
        Assert.Equal(initial, TextFields(added));
        Assert.Equal(AuditTag.Sampled | AuditTag.Authentication | AuditTag.Authorization, added.Tags);
        Assert.Equal(initial, TextFields(unchanged));
        Assert.Equal(added.Tags, unchanged.Tags);
        Assert.Equal(["a", "b", "c", "d", "e", "f", "g", "h"], TextFields(replaced));
        Assert.Equal(AuditTag.HealthCheck, replaced.Tags);
        Assert.Equal(["a", "b", "", "d", "e", "f", "other", "h"], TextFields(partial));
        Assert.Equal(AuditTag.None, partial.Tags);
    }

    [Fact]
    [Trait("Contract", "525-E04")]
    public Task LocalAndUtcWritesKeepExplicitMetadataAndHaveIndependentIdentifiers() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            var utc = new DateTime(2023, 4, 12, 11, 32, 8, DateTimeKind.Utc);
            await ExplicitEvent(utc).WriteAsync(TestContext.Current.CancellationToken);
            await ExplicitEvent(utc.ToLocalTime()).WriteAsync(TestContext.Current.CancellationToken);

            var envelopes = publisher.Events.Select(item => Assert.IsAssignableFrom<AuditEnvelope>(item)).ToArray();
            Assert.Collection(envelopes, CheckMetadata, CheckMetadata);
            Assert.NotEqual(envelopes[0].Id, envelopes[1].Id);

            void CheckMetadata(AuditEnvelope item)
            {
                Assert.NotEqual(Guid.Empty, item.Id);
                Assert.Equal(utc, item.OccurredAtUtc);
                Assert.Equal(DateTimeKind.Utc, item.OccurredAtUtc.Kind);
                Assert.Equal(DateTimeKind.Utc, item.ReceivedAtUtc.Kind);
                Assert.Equal("tenant-04", item.TenantId);
                Assert.Equal("user-04", item.UserId);
                Assert.Equal("Display 04", item.UserName);
                Assert.Equal("trace-04", item.TraceId);
                Assert.Equal("span-04", item.SpanId);
                Assert.Equal("correlation-04", item.CorrelationId);
                Assert.Equal("request-04", item.RequestId);
                Assert.Equal("source-04", item.Source);
                Assert.Equal(AuditSeverity.Critical, item.Severity);
                const AuditTag selected = AuditTag.Sampled | AuditTag.RetainedLong | AuditTag.HealthCheck;
                Assert.Equal(selected, item.Tags & selected);
            }
        });

    private static ValueTask WriteLoginAsync(CancellationToken token) =>
        Audit.ForSecurity(SecurityAction.LoginSucceeded).WriteAsync(token);

    private static string?[] TextFields(IAuditScope scope) =>
        [scope.TenantId, scope.UserId, scope.UserName, scope.TraceId, scope.SpanId, scope.CorrelationId, scope.RequestId, scope.Source];

    private static Audit.Builder ExplicitEvent(DateTime instant) =>
        Audit.ForSecurity(SecurityAction.LoginSucceeded)
            .At(instant)
            .WithTenant("tenant-04")
            .WithUser("user-04", "Display 04")
            .WithTrace("trace-04", "span-04")
            .WithCorrelation("correlation-04")
            .WithRequestId("request-04")
            .WithSource("source-04")
            .WithSeverity(AuditSeverity.Critical)
            .WithTags(AuditTag.Sampled | AuditTag.RetainedLong)
            .WithTags(AuditTag.HealthCheck);

    private sealed class Enricher(Action<IAuditEvent> callback) : IAuditEnricher
    {
        public void Enrich(IAuditEvent auditEvent) => callback(auditEvent);
    }
}

internal static class AuditTestHost
{
    internal static Task RecordingAsync(Func<RecordingPublisher, Task> exercise) =>
        PreservingDefaultsAsync(() =>
        {
            var publisher = new RecordingPublisher();
            Audit.Configure(publisher, new SystemTextJsonAuditSerializer());
            return exercise(publisher);
        });

    internal static async Task PreservingDefaultsAsync(Func<Task> exercise)
    {
        var publisher = Audit.Publisher;
        var serializer = Audit.Serializer;
        try
        {
            await exercise();
        }
        finally
        {
            Audit.Configure(publisher, serializer);
        }
    }
}

internal sealed class RecordingPublisher(Func<IAuditEvent, CancellationToken, ValueTask>? publish = null) : IAuditPublisher
{
    public IAuditScope CurrentScope { get; } = new DefaultAuditScope(
        null, null, null, null, null, null, null, null, AuditTag.None);

    internal List<IAuditEvent> Events { get; } = [];
    internal List<CancellationToken> Tokens { get; } = [];

    public ValueTask PublishAsync(IAuditEvent auditEvent, CancellationToken ct = default)
    {
        Events.Add(auditEvent);
        Tokens.Add(ct);
        return publish?.Invoke(auditEvent, ct) ?? ValueTask.CompletedTask;
    }
}
