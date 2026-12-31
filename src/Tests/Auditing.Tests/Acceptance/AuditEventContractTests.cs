using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;

namespace GhaylStack.Tests.Auditing.Acceptance;

[Collection("Audit525")]
[Trait("Surface", "PublicAudit")]
public sealed class AuditEventContractTests
{
    private const string Mask = "****";
    private const string Message = "The draft is incomplete";
    private const string Location = "/drafts/validation";
    private const string OrdinaryReason = "needs-review";

    [Fact]
    [Trait("Contract", "525-E05")]
    public Task MissingChangesAreRejectedBeforePublication() =>
        AuditTestHost.RecordingAsync(publisher =>
        {
            Assert.Throws<ArgumentNullException>("changes", () => Update(null!));
            Assert.Empty(publisher.Events);
            return Task.CompletedTask;
        });

    [Fact]
    [Trait("Contract", "525-E05")]
    public Task EntityChangesAreCapturedInOrderAndOnlyPresentSensitiveSidesAreMasked() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            var originals = Changes();
            var input = originals.ToList();
            var builder = Update(input);
            input.Clear();
            await builder.WriteAsync(TestContext.Current.CancellationToken);

            var item = SingleEvent(publisher);
            var payload = Assert.IsType<EntityChangeEventPayload>(item.Payload);
            var captured = payload.Changes.ToArray();
            var expected = Changes();
            captured.Length.ShouldBe(expected.Length);
            for (var index = 0; index < expected.Length; index++)
            {
                VerifyChange(expected[index], captured[index], redact: true);
                VerifyChange(expected[index], originals[index], redact: false);
            }

            NoMarkers(item, "Origin525", "Revised525", "Added525", "Removed525");
        });

    [Fact]
    [Trait("Contract", "525-E06")]
    public Task SettingAndClearingTheTransactionDoesNotRewriteEarlierEvents() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            var builder = Update([new PropertyChange("Count", "Int32", 1, 2, false)]);
            await builder.WriteAsync(TestContext.Current.CancellationToken);
            var assigned = builder.WithEntityTransactionId("transaction-06");
            await assigned.WriteAsync(TestContext.Current.CancellationToken);
            await assigned.WithEntityTransactionId(null).WriteAsync(TestContext.Current.CancellationToken);

            Assert.Collection(publisher.Events,
                item => VerifyTransaction(item, null),
                item => VerifyTransaction(item, "transaction-06"),
                item => VerifyTransaction(item, null));
        });

    [Fact]
    [Trait("Contract", "525-E06")]
    public Task SettingAnEntityTransactionPreservesSecurityContext() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            await Audit.ForSecurity(SecurityAction.LoginSucceeded)
                .WithSecurityContext("subject", "client", "local", OrdinaryReason)
                .WithEntityTransactionId("transaction-06")
                .WriteAsync(TestContext.Current.CancellationToken);

            var item = SingleEvent(publisher);
            Assert.Equal(AuditEventType.Security, item.EventType);
            Assert.Equal(AuditSeverity.Information, item.Severity);
            var payload = Assert.IsType<SecurityEventPayload>(item.Payload);
            Assert.Equal(SecurityAction.LoginSucceeded, payload.Action);
            VerifySecurityContext(payload);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-E07")]
    public Task ClaimSnapshotsRetainCaseAndSafeValuesWhileRemovingProtectedValues(bool clearMap) =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            var claims = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Zone"] = "upper",
                ["zone"] = "lower",
                ["Rank"] = 14,
                ["Ready"] = true,
                ["Optional"] = null,
                ["Api-Key"] = "Api525",
                ["e_mail"] = "Mail525",
                ["Phone"] = 83170525,
                ["NationalId"] = "Identity525",
                ["Authorization"] = null,
                ["Hint"] = "Bearer Bearer525FixtureOnly",
            };
            var builder = Audit.ForSecurity(SecurityAction.LoginFailed)
                .WithSecurityContext("subject", "client", "local", OrdinaryReason, claims);
            if (clearMap)
            {
                claims.Clear();
            }
            else
            {
                claims["Zone"] = "changed";
                claims["Phone"] = null;
                claims["Extra"] = "late";
            }

            await builder.WriteAsync(TestContext.Current.CancellationToken);
            var item = SingleEvent(publisher);
            Assert.Equal(AuditEventType.Security, item.EventType);
            Assert.Equal(AuditSeverity.Warning, item.Severity);
            var payload = Assert.IsType<SecurityEventPayload>(item.Payload);
            Assert.Equal(SecurityAction.LoginFailed, payload.Action);
            VerifySecurityContext(payload);
            var snapshot = payload.ClaimsSnapshot;
            Assert.NotNull(snapshot);
            snapshot.Count.ShouldBe(11);
            Field("upper", snapshot["Zone"], "Uppercase claim");
            Field("lower", snapshot["zone"], "Lowercase claim");
            Field(14, snapshot["Rank"], "Numeric claim");
            Field(true, snapshot["Ready"], "Boolean claim");
            Field(null, snapshot["Optional"], "Null claim");
            Field(null, snapshot["Authorization"], "Protected null claim");
            foreach (var key in new[] { "Api-Key", "e_mail", "Phone", "NationalId", "Hint" })
            {
                Field(Mask, snapshot[key], key);
            }

            NoMarkers(item, "Api525", "Mail525", "83170525", "Identity525", "Bearer525FixtureOnly");
        });

    [Fact]
    [Trait("Contract", "525-E07")]
    public Task APasswordAssignmentMasksTheWholeReason() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            await Audit.ForSecurity(SecurityAction.LoginSucceeded)
                .WithSecurityContext(reasonCode: "retry password=Reason525Fixture later")
                .WriteAsync(TestContext.Current.CancellationToken);

            var item = SingleEvent(publisher);
            Assert.Equal(AuditSeverity.Information, item.Severity);
            var payload = Assert.IsType<SecurityEventPayload>(item.Payload);
            Field(Mask, payload.ReasonCode, nameof(payload.ReasonCode));
            NoMarkers(item, "Reason525Fixture");
        });

    [Fact]
    [Trait("Contract", "525-E08")]
    public Task NullExceptionIsRejectedAndAnOrdinaryExceptionHasNoData() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            Assert.Throws<ArgumentNullException>("ex", () => Audit.ForException(null!));
            Assert.Empty(publisher.Events);
            await Audit.ForException(new InvalidOperationException(Message))
                .WriteAsync(TestContext.Current.CancellationToken);
            var payload = ExceptionPayload(SingleEvent(publisher));
            Field(null, payload.Data, nameof(payload.Data));
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Contract", "525-E08")]
    public Task ScalarExceptionDataRetainsItsRuntimeTypesAndProtectedNullsAreMasked(bool protectedNull) =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            var instant = new DateTime(2023, 8, 10, 17, 30, 0, DateTimeKind.Utc);
            var offset = new DateTimeOffset(2024, 2, 10, 13, 45, 0, TimeSpan.FromHours(3));
            var safe = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Label"] = "draft",
                ["Optional"] = null,
                ["Ready"] = true,
                ["Count"] = 23,
                ["Run"] = new Guid("8b87c49b-c095-4021-96c1-5df0d61f46b4"),
                ["Instant"] = instant,
                ["Offset"] = offset,
                ["Duration"] = TimeSpan.FromSeconds(17),
                ["Amount"] = 12.75m,
            };
            var error = new InvalidOperationException(Message);
            foreach (var pair in safe)
            {
                error.Data.Add(pair.Key, pair.Value);
            }

            var nested = new { Item = "Object525" };
            var protectedValue = protectedNull ? null : "Header525";
            error.Data.Add(17, "numbered");
            error.Data.Add(string.Empty, "Empty525");
            error.Data.Add("Details", nested);
            error.Data.Add("Authorization", protectedValue);
            await Audit.ForException(error, ExceptionArea.Worker, Location).WriteAsync(TestContext.Current.CancellationToken);

            var item = SingleEvent(publisher);
            var payload = ExceptionPayload(item);
            Field(Message, payload.Message, nameof(payload.Message));
            var type = typeof(InvalidOperationException);
            var knownType = payload.ExceptionType == type.Name || payload.ExceptionType == type.FullName;
            Assert.True(knownType, nameof(payload.ExceptionType));
            Assert.Equal(ExceptionArea.Worker, payload.Area);
            Field(Location, payload.RouteOrLocation, nameof(payload.RouteOrLocation));
            var data = payload.Data;
            Assert.NotNull(data);
            data.Count.ShouldBe(safe.Count + 3);
            foreach (var pair in safe)
            {
                Field(pair.Value, data[pair.Key], pair.Key);
                Field(pair.Value, error.Data[pair.Key], "Original scalar");
            }

            Assert.Equal(DateTimeKind.Utc, Assert.IsType<DateTime>(data["Instant"]).Kind);
            Assert.Equal(offset.Offset, Assert.IsType<DateTimeOffset>(data["Offset"]).Offset);
            var hasBlankKey = data.ContainsKey(string.Empty);
            Assert.False(hasBlankKey, "Empty data key");
            Field("numbered", data["17"], "Numeric key");
            Field(Mask, data["Details"], "Nested data");
            Field(Mask, data["Authorization"], "Protected data");
            Field(nested, error.Data["Details"], "Original nested data");
            Field(protectedValue, error.Data["Authorization"], "Original protected data");
            Field("Empty525", error.Data[string.Empty], "Original empty key");
            NoMarkers(item, "Object525", "Empty525", "Header525");
        });

    [Fact]
    [Trait("Contract", "525-E09")]
    public Task CredentialAssignmentMasksTheWholeExceptionMessage() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            const string original = "validation password=Message525Fixture halted";
            var error = new InvalidOperationException(original);
            await Audit.ForException(error).WriteAsync(TestContext.Current.CancellationToken);
            var item = SingleEvent(publisher);
            Field(Mask, ExceptionPayload(item).Message, "Message");
            Field(original, error.Message, "Original message");
            NoMarkers(item, "Message525Fixture");
        });

    [Fact]
    [Trait("Contract", "525-E09")]
    public Task AddressInOrdinaryDataMasksTheWholeValue() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            const string original = "return to address525@example.invalid for review";
            var error = new InvalidOperationException(Message);
            error.Data.Add("Note", original);
            await Audit.ForException(error).WriteAsync(TestContext.Current.CancellationToken);
            var item = SingleEvent(publisher);
            var data = ExceptionPayload(item).Data;
            Assert.NotNull(data);
            Field(Mask, data["Note"], "Data value");
            Field(original, error.Data["Note"], "Original data value");
            NoMarkers(item, "address525");
        });

    [Fact]
    [Trait("Contract", "525-E09")]
    public Task CredentialAssignmentInADataKeyMasksTheWholeKey() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            const string key = "before password=Key525Fixture after";
            var error = new InvalidOperationException(Message);
            error.Data.Add(key, "draft");
            await Audit.ForException(error).WriteAsync(TestContext.Current.CancellationToken);
            var item = SingleEvent(publisher);
            var data = ExceptionPayload(item).Data;
            Assert.NotNull(data);
            data.Count.ShouldBe(1);
            Field(Mask, data.Keys.Single(), "Data key");
            Field("draft", error.Data[key], "Original key");
            NoMarkers(item, "Key525Fixture");
        });

    [Fact]
    [Trait("Contract", "525-E09")]
    public Task ThrownExceptionsHaveBoundedPathFreeFramesAndKeepExplicitSeverity() =>
        AuditTestHost.RecordingAsync(async publisher =>
        {
            var error = Assert.Throws<InvalidOperationException>(() => FailAtDepth(28));
            await Audit.ForException(error, severity: AuditSeverity.Trace).WriteAsync(TestContext.Current.CancellationToken);
            var item = SingleEvent(publisher);
            Assert.Equal(AuditSeverity.Trace, item.Severity);
            var frames = Frames(ExceptionPayload(item).StackTop);
            Assert.InRange(frames.Length, 1, 20);
            var containsPath = frames.Any(frame =>
                frame.Contains('/', StringComparison.Ordinal) || frame.Contains('\\', StringComparison.Ordinal));
            Assert.False(containsPath, "Stack source directory");
        });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FailAtDepth(int depth)
    {
        if (depth == 0)
        {
            throw new InvalidOperationException(Message);
        }

        FailAtDepth(depth - 1);
        GC.KeepAlive(depth);
    }

    private static string[] Frames(object? stack) => stack switch
    {
        null => [],
        string text => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries),
        IEnumerable<string> lines => lines.ToArray(),
        _ => throw new InvalidOperationException("Unexpected stack entry format"),
    };

    private static Audit.Builder Update(IEnumerable<PropertyChange> changes) =>
        Audit.ForEntityChange("Ledger", "demo", "Rows", "Draft", "row-525", EntityOperation.Update, changes);

    private static PropertyChange[] Changes() =>
    [
        new("Count", "Int32", 1, 2, false),
        new("Both", "String", "Origin525", "Revised525", true),
        new("NewOnly", "String", null, "Added525", true),
        new("OldOnly", "String", "Removed525", null, true),
        new("Neither", null, null, null, true),
    ];

    private static void VerifyChange(PropertyChange expected, PropertyChange actual, bool redact)
    {
        Field(expected.Name, actual.Name, nameof(actual.Name));
        Field(expected.DataType, actual.DataType, nameof(actual.DataType));
        Field(expected.IsSensitive, actual.IsSensitive, nameof(actual.IsSensitive));
        var sensitive = redact && expected.IsSensitive;
        Field(sensitive && expected.OldValue is not null ? Mask : expected.OldValue, actual.OldValue, nameof(actual.OldValue));
        Field(sensitive && expected.NewValue is not null ? Mask : expected.NewValue, actual.NewValue, nameof(actual.NewValue));
    }

    private static void VerifyTransaction(IAuditEvent item, string? expected)
    {
        Assert.Equal(AuditEventType.EntityChange, item.EventType);
        Assert.Equal(AuditSeverity.Information, item.Severity);
        var payload = Assert.IsType<EntityChangeEventPayload>(item.Payload);
        Field("Ledger", payload.DbContext, nameof(payload.DbContext));
        Field("demo", payload.Schema, nameof(payload.Schema));
        Field("Rows", payload.Table, nameof(payload.Table));
        Field("Draft", payload.EntityName, nameof(payload.EntityName));
        Field("row-525", payload.Key, nameof(payload.Key));
        Assert.Equal(EntityOperation.Update, payload.Operation);
        Field(expected, payload.TransactionId, nameof(payload.TransactionId));
        VerifyChange(new PropertyChange("Count", "Int32", 1, 2, false), Assert.Single(payload.Changes), redact: false);
    }

    private static void VerifySecurityContext(SecurityEventPayload payload)
    {
        Field("subject", payload.SubjectId, nameof(payload.SubjectId));
        Field("client", payload.ClientId, nameof(payload.ClientId));
        Field("local", payload.AuthMethod, nameof(payload.AuthMethod));
        Field(OrdinaryReason, payload.ReasonCode, nameof(payload.ReasonCode));
    }

    private static ExceptionEventPayload ExceptionPayload(IAuditEvent item)
    {
        Assert.Equal(AuditEventType.Exception, item.EventType);
        return Assert.IsType<ExceptionEventPayload>(item.Payload);
    }

    private static IAuditEvent SingleEvent(RecordingPublisher publisher)
    {
        publisher.Events.Count.ShouldBe(1);
        return publisher.Events[0];
    }

    // Report only the field identifier. A broken redactor must not echo its input into CI.
    private static void Field(object? expected, object? observed, string field)
    {
        var matches = expected?.GetType() == observed?.GetType() && Equals(expected, observed);
        Assert.True(matches, field);
    }

    private static void NoMarkers(IAuditEvent item, params string[] markers)
    {
        object?[] metadata = [item.TenantId, item.UserId, item.UserName, item.TraceId, item.SpanId,
            item.CorrelationId, item.RequestId, item.Source];
        var exposed = metadata.Concat(Fields(item.Payload))
            .Select(value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)
            .Any(ContainsMarker);
        Assert.False(exposed, "Protected event field");

        var json = Audit.Serializer.SerializePayload(item.Payload);
        Assert.False(ContainsMarker(json), "Protected JSON field");
        using var document = JsonDocument.Parse(json);
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        Assert.NotEmpty(document.RootElement.EnumerateObject());

        bool ContainsMarker(string value) => markers.Any(marker => value.Contains(marker, StringComparison.Ordinal));
    }

    private static IEnumerable<object?> Fields(object payload) => payload switch
    {
        EntityChangeEventPayload entity =>
        [
            entity.DbContext, entity.Schema, entity.Table, entity.EntityName, entity.Key, entity.TransactionId,
            .. entity.Changes.SelectMany(change => new[] { change.Name, change.DataType, change.OldValue, change.NewValue }),
        ],
        SecurityEventPayload security =>
        [
            security.SubjectId, security.ClientId, security.AuthMethod, security.ReasonCode,
            .. Pairs(security.ClaimsSnapshot),
        ],
        ExceptionEventPayload error =>
        [
            error.ExceptionType, error.Message, error.RouteOrLocation,
            .. Frames(error.StackTop), .. Pairs(error.Data),
        ],
        _ => throw new InvalidOperationException("Unexpected event family"),
    };

    private static IEnumerable<object?> Pairs(IReadOnlyDictionary<string, object?>? entries) =>
        entries?.SelectMany(pair => new[] { pair.Key, pair.Value }) ?? [];
}
