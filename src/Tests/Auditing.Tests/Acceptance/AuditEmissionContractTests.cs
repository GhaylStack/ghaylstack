using System.Text.Json;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace GhaylStack.Auditing.Tests.Acceptance;

public sealed class AuditEmissionContractTests
{
    private static readonly DateTimeOffset Instant = new(2032, 5, 18, 10, 11, 12, TimeSpan.Zero);

    [Fact]
    public async Task Missing_event_data_is_rejected_without_publishing()
    {
        var publisher = new Recorder();
        var interceptor = new AuditingSaveChangesInterceptor(publisher, new FixedClock());
        await Assert.ThrowsAsync<ArgumentNullException>("eventData", () =>
            interceptor.SavingChangesAsync(null!, default, TestContext.Current.CancellationToken).AsTask());
        Assert.Empty(publisher.Calls);
    }

    [Fact]
    public async Task One_save_keeps_three_aliases_separate_even_for_equal_keys()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var publisher = new Recorder();
        await using var db = Open(publisher);
        db.AddRange(
            new Member { Id = 42, GroupId = 42, Label = "teal" },
            new Group { Id = 42, Label = "purple" },
            new Grant { Id = 42, Label = "amber" });

        Assert.Equal(3, await db.SaveChangesAsync(source.Token));
        var events = publisher.Payloads(source.Token);
        Assert.Equal(3, events.Length);
        AssertAddition(events, "Member.v2/Local", "DirectoryRows", "directory", "teal");
        AssertAddition(events, "Group:Review-08", "TeamRows", "directory", "purple");
        AssertAddition(events, "grant.ALLOW_7", "AccessRows", null, "amber");
        Assert.Distinct(publisher.Calls.Select(c => Assert.IsType<AuditEnvelope>(c.Event).Id));
    }

    [Fact]
    public async Task Unannotated_rows_keep_their_own_class_name_and_individual_keys()
    {
        var token = TestContext.Current.CancellationToken;
        var publisher = new Recorder();
        await using var db = Open(publisher);
        db.AddRange(new Memo { Id = 42, Label = "first" }, new Memo { Id = 43, Label = "second" });
        Assert.Equal(2, await db.SaveChangesAsync(token));
        var events = publisher.Payloads(token);
        Assert.Equal(2, events.Length);
        var first = Assert.Single(events, p => p.Key == "Id:42");
        var second = Assert.Single(events, p => p.Key == "Id:43");
        Assert.Equal("Memo", first.EntityName);
        Assert.Equal("Memo", second.EntityName);
        Assert.Equal("Notes", first.Table);
        Assert.Equal("Notes", second.Table);
        Assert.Equal("first", Assert.Single(first.Changes).NewValue);
        Assert.Equal("second", Assert.Single(second.Changes).NewValue);
    }

    [Fact]
    public async Task Save_cycle_distinguishes_insert_update_soft_delete_restore_and_delete()
    {
        var token = TestContext.Current.CancellationToken;
        var publisher = new Recorder();
        await using var db = Open(publisher);
        var group = new Group { Id = 42, Label = "coral" };
        db.Add(group);

        var insert = await SaveGroupAsync(db, publisher, EntityOperation.Insert, 1);
        AssertChange(insert, "Label", null, "coral");
        AssertChange(insert, "IsDeleted", null, false);

        group.Label = "indigo";
        var update = await SaveGroupAsync(db, publisher, EntityOperation.Update, 2);
        Assert.Single(update.Changes);
        AssertChange(update, "Label", "coral", "indigo");

        group.IsDeleted = true;
        var softDelete = await SaveGroupAsync(db, publisher, EntityOperation.SoftDelete, 4);
        Assert.Single(softDelete.Changes);
        AssertChange(softDelete, "IsDeleted", false, true);

        group.IsDeleted = false;
        var restore = await SaveGroupAsync(db, publisher, EntityOperation.Update, 2);
        AssertChange(restore, "IsDeleted", true, false);

        db.Remove(group);
        var delete = await SaveGroupAsync(db, publisher, EntityOperation.Delete, 3);
        AssertChange(delete, "Label", "indigo", null);
        AssertChange(delete, "IsDeleted", false, null);
        Assert.False(await db.Set<Group>().AnyAsync(token));
    }

    [Fact]
    public async Task Empty_differences_and_non_auditable_fields_do_not_emit_changes()
    {
        var token = TestContext.Current.CancellationToken;
        var publisher = new Recorder();
        await using var db = Open(publisher);
        var member = new Member
        {
            Id = 42, GroupId = 5, Label = "steady", Revision = 1,
            Avatar = new Uri("urn:avatar:one"), Stamp = [3, 5, 8], Scratch = "left"
        };
        db.Add(member);
        db.Entry(member).Property<int>("Slot").CurrentValue = 1;
        Assert.Equal(1, await db.SaveChangesAsync(token));
        var insert = Assert.Single(publisher.Payloads(token));
        var names = insert.Changes.Select(c => c.Name).ToArray();
        Assert.Contains("Label", names);
        Assert.DoesNotContain("Id", names);
        Assert.DoesNotContain("Slot", names);
        Assert.DoesNotContain("Avatar", names);
        Assert.DoesNotContain("Scratch", names);
        Assert.DoesNotContain("Revision", names);
        Assert.DoesNotContain("GroupId", names);
        publisher.Calls.Clear();

        Assert.Equal(0, await db.SaveChangesAsync(token));
        Assert.Empty(publisher.Calls);

        db.Entry(member).Property(m => m.Label).IsModified = true;
        Assert.Equal(1, await db.SaveChangesAsync(token));
        Assert.Empty(publisher.Calls);

        member.GroupId = 6;
        member.Avatar = new Uri("urn:avatar:two");
        member.Revision = 2;
        member.Scratch = "right";
        db.Entry(member).Property<int>("Slot").CurrentValue = 2;
        Assert.Equal(1, await db.SaveChangesAsync(token));
        Assert.Empty(publisher.Calls);

        member.Stamp = [3, 5, 8];
        db.Entry(member).Property(m => m.Stamp).IsModified = true;
        Assert.Equal(1, await db.SaveChangesAsync(token));
        Assert.Empty(publisher.Calls);
    }

    [Fact]
    public async Task Exempt_rows_never_emit_even_when_saved_with_an_eligible_row()
    {
        var token = TestContext.Current.CancellationToken;
        var publisher = new Recorder();
        await using var db = Open(publisher);
        var checkpoint = new Checkpoint { Id = 42, Label = "pending" };
        db.AddRange(checkpoint, new Memo { Id = 42, Label = "public" });
        Assert.Equal(2, await db.SaveChangesAsync(token));
        Assert.Equal("Memo", Assert.Single(publisher.Payloads(token)).EntityName);
        publisher.Calls.Clear();

        checkpoint.Label = "done";
        Assert.Equal(1, await db.SaveChangesAsync(token));
        db.Remove(checkpoint);
        Assert.Equal(1, await db.SaveChangesAsync(token));
        Assert.Empty(publisher.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_sensitive_side_masks_both_values_in_the_event_and_json(bool sensitiveBefore)
    {
        const string shaped = "Bearer synthetic-example-for-audit-only";
        const string ordinary = "opaque-mauve";
        const string marked = "private-ochre";
        string[] forbidden =
        [
            "left-fern", "right-fern", "left-dune", "right-dune",
            "left-snow", "right-snow", "left-iris", "right-iris", marked, shaped
        ];
        var token = TestContext.Current.CancellationToken;
        var publisher = new Recorder();
        await using var db = Open(publisher);
        var row = new Preferences
        {
            Id = 42, Label = "blue", Accent = "left-fern", Shade = "left-dune",
            PasswordHash = "left-snow", Scratch = "left-iris", Description = sensitiveBefore ? shaped : ordinary,
            Tint = sensitiveBefore ? marked : null
        };
        db.Add(row);
        Assert.Equal(1, await db.SaveChangesAsync(token));
        var insert = Assert.Single(publisher.Payloads(token));
        AssertMasked(insert, "Accent", false, true);
        AssertMasked(insert, "Shade", false, true);
        AssertMasked(insert, "PasswordHash", false, true);
        AssertChange(insert, "Label", null, "blue");
        if (sensitiveBefore)
        {
            AssertMasked(insert, "Description", false, true);
            AssertMasked(insert, "Tint", false, true);
        }
        else
        {
            AssertChange(insert, "Description", null, ordinary);
        }
        AssertSerialized(insert, forbidden);
        publisher.Calls.Clear();

        row.Label = "green";
        row.Accent = "right-fern";
        row.Shade = "right-dune";
        row.PasswordHash = "right-snow";
        row.Scratch = "right-iris";
        row.Description = sensitiveBefore ? ordinary : shaped;
        row.Tint = sensitiveBefore ? null : marked;
        Assert.Equal(1, await db.SaveChangesAsync(token));
        var update = Assert.Single(publisher.Payloads(token));
        Assert.Equal(EntityOperation.Update, update.Operation);
        Assert.Equal("Preferences", update.EntityName);
        Assert.Equal("OptionsRows", update.Table);
        Assert.Equal("Id:42", update.Key);
        Assert.Equal(["Accent", "Description", "Label", "PasswordHash", "Shade", "Tint"],
            update.Changes.Select(c => c.Name).Order(StringComparer.Ordinal));
        AssertChange(update, "Label", "blue", "green");
        AssertMasked(update, "Accent", true, true);
        AssertMasked(update, "Shade", true, true);
        AssertMasked(update, "PasswordHash", true, true);
        AssertMasked(update, "Description", true, true);
        AssertMasked(update, "Tint", sensitiveBefore, !sensitiveBefore);
        AssertSerialized(update, [.. forbidden, ordinary]);
        publisher.Calls.Clear();

        db.Remove(row);
        Assert.Equal(1, await db.SaveChangesAsync(token));
        var delete = Assert.Single(publisher.Payloads(token));
        AssertMasked(delete, "Accent", true, false);
        AssertMasked(delete, "Shade", true, false);
        AssertMasked(delete, "PasswordHash", true, false);
        AssertChange(delete, "Label", "green", null);
        if (!sensitiveBefore)
        {
            AssertMasked(delete, "Description", true, false);
            AssertMasked(delete, "Tint", true, false);
        }
        else
        {
            AssertChange(delete, "Description", ordinary, null);
        }
        AssertSerialized(delete, forbidden);
    }

    [Fact]
    public async Task Publication_failure_reaches_the_caller_before_data_is_saved()
    {
        var token = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException("Publication declined");
        var publisher = new Recorder(_ => ValueTask.FromException(failure));
        await using var db = Open(publisher);
        var row = new Memo { Id = 42, Label = "proposed" };
        db.Add(row);
        var observed = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(token));
        Assert.Same(failure, observed);
        Assert.Equal(EntityOperation.Insert, Assert.Single(publisher.Payloads(token)).Operation);
        Assert.Equal(EntityState.Added, db.Entry(row).State);
        Assert.False(await db.Set<Memo>().AnyAsync(token));
    }

    [Fact]
    public async Task Cancellation_during_publication_leaves_the_row_pending()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var publisher = new Recorder(async token =>
        {
            await source.CancelAsync().ConfigureAwait(true);
            token.ThrowIfCancellationRequested();
        });
        await using var db = Open(publisher);
        var row = new Memo { Id = 42, Label = "proposed" };
        db.Add(row);
        var observed = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => db.SaveChangesAsync(source.Token));
        Assert.Equal(source.Token, observed.CancellationToken);
        Assert.Equal(EntityOperation.Insert, Assert.Single(publisher.Payloads(source.Token)).Operation);
        Assert.Equal(EntityState.Added, db.Entry(row).State);
        Assert.False(await db.Set<Memo>().AnyAsync(TestContext.Current.CancellationToken));
    }

    private static void AssertAddition(
        EntityChangeEventPayload[] events, string alias, string table, string? schema, string label)
    {
        var payload = Assert.Single(events, p => p.EntityName == alias);
        Assert.Equal(table, payload.Table);
        Assert.Equal(schema, payload.Schema);
        Assert.Equal("Id:42", payload.Key);
        Assert.Equal(EntityOperation.Insert, payload.Operation);
        AssertChange(payload, "Label", null, label);
        AssertSerialized(payload);
    }

    private static async Task<EntityChangeEventPayload> SaveGroupAsync(
        AuditContext db, Recorder publisher, EntityOperation operation, int code)
    {
        var token = TestContext.Current.CancellationToken;
        publisher.Calls.Clear();
        Assert.Equal(1, await db.SaveChangesAsync(token).ConfigureAwait(true));
        var payload = Assert.Single(publisher.Payloads(token));
        Assert.Equal("Group:Review-08", payload.EntityName);
        Assert.Equal("TeamRows", payload.Table);
        Assert.Equal("directory", payload.Schema);
        Assert.Equal("Id:42", payload.Key);
        Assert.Equal(operation, payload.Operation);
        Assert.Equal(code, (int)payload.Operation);
        AssertSerialized(payload);
        return payload;
    }

    private static void AssertChange(EntityChangeEventPayload payload, string name, object? before, object? after)
    {
        var change = payload.Changes.Single(c => c.Name == name);
        Assert.False(change.IsSensitive);
        Assert.Equal(before, change.OldValue);
        Assert.Equal(after, change.NewValue);
    }

    private static void AssertMasked(EntityChangeEventPayload payload, string name, bool before, bool after)
    {
        // Keep sensitive values out of assertion diagnostics even if masking regresses.
        var change = payload.Changes.Single(c => c.Name == name);
        Assert.True(change.IsSensitive, name);
        Assert.True(before ? change.OldValue is "****" : change.OldValue is null, name);
        Assert.True(after ? change.NewValue is "****" : change.NewValue is null, name);
    }

    private static void AssertSerialized(EntityChangeEventPayload payload, params string[] forbidden)
    {
        Assert.DoesNotContain("Scratch", payload.Changes.Select(c => c.Name));
        var before = payload.Changes.Select(c => c with { }).ToArray();
        var serializer = new SystemTextJsonAuditSerializer();
        var json = serializer.SerializePayload(payload);
        bool leaks = forbidden.Any(value => json.Contains(value, StringComparison.Ordinal));
        Assert.False(leaks, "A protected value appears in serialized output.");
        Assert.Equal(before, payload.Changes);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("AuditContext", root.GetProperty("dbContext").GetString());
        Assert.Equal(payload.EntityName, root.GetProperty("entityName").GetString());
        Assert.Equal(payload.Table, root.GetProperty("table").GetString());
        Assert.Equal(payload.Key, root.GetProperty("key").GetString());
        Assert.Equal(payload.Operation.ToString(), root.GetProperty("operation").GetString());
        Assert.False(root.TryGetProperty("transactionId", out _));
        if (payload.Schema is null)
        {
            Assert.False(root.TryGetProperty("schema", out _));
        }
        else
        {
            Assert.Equal(payload.Schema, root.GetProperty("schema").GetString());
        }

        var changes = root.GetProperty("changes").EnumerateArray()
            .ToDictionary(c => c.GetProperty("name").GetString()!, StringComparer.Ordinal);
        Assert.Equal(before.Select(c => c.Name).Order(StringComparer.Ordinal), changes.Keys.Order(StringComparer.Ordinal));
        foreach (var expected in before)
        {
            var actual = changes[expected.Name];
            Assert.Equal(expected.DataType, actual.GetProperty("dataType").GetString());
            Assert.Equal(expected.IsSensitive, actual.GetProperty("isSensitive").GetBoolean());
            AssertValue(actual, "oldValue", expected.OldValue);
            AssertValue(actual, "newValue", expected.NewValue);
        }
    }

    private static void AssertValue(JsonElement property, string side, object? expected)
    {
        if (expected is null)
        {
            Assert.False(property.TryGetProperty(side, out _));
            return;
        }

        bool equivalent = JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected), property.GetProperty(side));
        Assert.True(equivalent, side);
    }

    private static AuditContext Open(Recorder publisher)
    {
        var options = new DbContextOptionsBuilder<AuditContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .AddInterceptors(new AuditingSaveChangesInterceptor(publisher, new FixedClock()))
            .Options;
        return new AuditContext(options);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Instant;
    }

    private sealed class Recorder(Func<CancellationToken, ValueTask>? onPublish = null) : IAuditPublisher
    {
        public List<(IAuditEvent Event, CancellationToken Token)> Calls { get; } = [];

        public IAuditScope CurrentScope => throw new InvalidOperationException("No request in this test.");

        public ValueTask PublishAsync(IAuditEvent auditEvent, CancellationToken ct = default)
        {
            Calls.Add((auditEvent, ct));
            return onPublish?.Invoke(ct) ?? ValueTask.CompletedTask;
        }

        public EntityChangeEventPayload[] Payloads(CancellationToken token) => Calls.Select(call =>
        {
            Assert.Equal(token, call.Token);
            var envelope = Assert.IsType<AuditEnvelope>(call.Event);
            Assert.NotEqual(Guid.Empty, envelope.Id);
            Assert.Equal(Instant.UtcDateTime, envelope.ReceivedAtUtc);
            Assert.Equal(Instant.UtcDateTime, envelope.OccurredAtUtc);
            Assert.Equal(DateTimeKind.Utc, envelope.ReceivedAtUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, envelope.OccurredAtUtc.Kind);
            Assert.Equal(AuditEventType.EntityChange, envelope.EventType);
            Assert.Equal(1, (int)envelope.EventType);
            Assert.Equal(AuditSeverity.Information, envelope.Severity);
            Assert.Equal(3, (int)envelope.Severity);
            Assert.Equal(AuditTag.None, envelope.Tags);
            Assert.Equal(0, (int)envelope.Tags);
            Assert.Equal("AuditContext", envelope.Source);
            Assert.Null(envelope.UserId);
            Assert.Null(envelope.TenantId);
            var payload = Assert.IsType<EntityChangeEventPayload>(envelope.Payload);
            Assert.Equal("AuditContext", payload.DbContext);
            Assert.Null(payload.TransactionId);
            return payload;
        }).ToArray();
    }

    private sealed class AuditContext(DbContextOptions<AuditContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var members = modelBuilder.Entity<Member>();
            members.ToTable("DirectoryRows", "directory");
            members.Property<int>("Slot");
            members.Property(m => m.Revision).IsConcurrencyToken();
            members.Property(m => m.Avatar).HasConversion<string>();
            members.HasOne<Group>().WithMany().HasForeignKey(m => m.GroupId).IsRequired();

            modelBuilder.Entity<Group>().ToTable("TeamRows", "directory");
            modelBuilder.Entity<Grant>().ToTable("AccessRows");
            modelBuilder.Entity<Memo>().ToTable("Notes");
            modelBuilder.Entity<Checkpoint>().ToTable("LocalCheckpoints");
            modelBuilder.Entity<Preferences>().ToTable("OptionsRows");
        }
    }

    [StoredName("Member.v2/Local")]
    private sealed class Member
    {
        public int Id { get; init; }
        public int GroupId { get; set; }
        public required string Label { get; init; }
        public int Revision { get; set; }
        public Uri? Avatar { get; set; }
        public byte[]? Stamp { get; set; }
        [AuditIgnore] public string? Scratch { get; set; }
    }

    [StoredName("Group:Review-08")]
    private sealed class Group
    {
        public int Id { get; init; }
        public required string Label { get; set; }
        public bool IsDeleted { get; set; }
    }

    [StoredName("grant.ALLOW_7")]
    private sealed class Grant
    {
        public int Id { get; init; }
        public required string Label { get; init; }
    }

    private sealed class Memo
    {
        public int Id { get; init; }
        public required string Label { get; init; }
    }

    private sealed class Checkpoint : IAuditExempt
    {
        public int Id { get; init; }
        public required string Label { get; set; }
    }

    private sealed class Preferences
    {
        public int Id { get; init; }
        public required string Label { get; set; }
        public required string Description { get; set; }
        public required string PasswordHash { get; set; }
        [AuditSensitive] public string? Tint { get; set; }
        [AuditSensitive(hash: true)] public required string Accent { get; set; }
        [AuditSensitive(redact: true)] public required string Shade { get; set; }
        [AuditIgnore] public required string Scratch { get; set; }
    }
}
