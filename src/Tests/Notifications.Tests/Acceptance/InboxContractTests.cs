using System.Data.Common;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Domain;
using GhaylStack.Modules.Notifications.Features.v1.GetUnreadCount;
using GhaylStack.Modules.Notifications.Features.v1.MarkAllNotificationsRead;
using Mediator;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Notifications.Tests.Acceptance;

public sealed class InboxContractTests
{
    private const string North = "north-test";
    private const string South = "south-test";
    private static readonly Guid Owner = Guid.Parse("7abc2ded-ae12-4311-8613-cda912429d6f");
    private static readonly Guid Other = Guid.Parse("c3e81c2e-edb4-4cf2-a792-48b4046cc501");
    private static readonly DateTime Historical = new(2009, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    [Fact]
    public void Factory_is_the_only_public_creation_path_and_exposes_the_documented_shape()
    {
        var entity = typeof(Notification);
        Assert.True(entity.IsSealed);
        Assert.Equal(typeof(AggregateRoot<Guid>), entity.BaseType);
        Assert.Empty(entity.GetConstructors());

        var nullable = new NullabilityInfoContext();
        var properties = entity.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        string[] requiredText = ["UserId", "Type", "Title", "Source", "MetadataJson"];
        string[] optionalText = ["Body", "Link"];
        Assert.Equal(9, properties.Length);
        foreach (var name in requiredText.Concat(optionalText).Concat(["CreatedAtUtc", "ReadAtUtc"]))
        {
            var property = Assert.Single(properties, p => p.Name == name);
            Assert.True(property.GetMethod?.IsPublic);
            Assert.True(property.SetMethod?.IsPrivate);
            var type = name switch
            {
                "CreatedAtUtc" => typeof(DateTime),
                "ReadAtUtc" => typeof(DateTime?),
                _ => typeof(string)
            };
            Assert.Equal(type, property.PropertyType);
            var isNullable = name == "ReadAtUtc" || optionalText.Contains(name);
            Assert.Equal(isNullable ? NullabilityState.Nullable : NullabilityState.NotNull, nullable.Create(property).ReadState);
        }

        var factory = Assert.Single(entity.GetMethods(BindingFlags.Static | BindingFlags.Public), m => m.Name == "Create");
        Assert.Equal(entity, factory.ReturnType);
        var parameters = factory.GetParameters();
        Assert.Equal(new[] { "userId", "type", "title", "body", "link", "source", "metadata", "deliveryId" },
            parameters.Select(p => p.Name));
        Assert.Equal(new[] { typeof(string), typeof(string), typeof(string), typeof(string), typeof(string),
            typeof(string), typeof(object), typeof(Guid?) }, parameters.Select(p => p.ParameterType));
        Assert.All(parameters, p =>
        {
            var isNullable = p.Name is "body" or "link" or "metadata" or "deliveryId";
            Assert.Equal(isNullable ? NullabilityState.Nullable : NullabilityState.NotNull, nullable.Create(p).ReadState);
            Assert.Equal(p.Name == "deliveryId", p.IsOptional);
        });
        Assert.Null(parameters[^1].DefaultValue);
        var mark = Assert.Single(entity.GetMethods(BindingFlags.Public | BindingFlags.Instance), m => m.Name == "MarkRead");
        Assert.Empty(mark.GetParameters());
        Assert.Equal(typeof(void), mark.ReturnType);
    }

    [Fact]
    public void Absent_identity_uses_fresh_version_seven_ids_and_an_explicit_identity_never_merges_instances()
    {
        var first = Notification.Create(userId: "unstructured", type: "type", title: "title",
            body: null, link: null, source: "origin", metadata: null);
        var second = Notification.Create("unstructured", "type", "title", null, null, "origin", null, deliveryId: null);
        Assert.Equal(7, first.Id.Version);
        Assert.Equal(7, second.Id.Version);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("{}", first.MetadataJson);
        Assert.Null(first.Body);
        Assert.Null(first.Link);
        Assert.Null(first.ReadAtUtc);
        Assert.Empty(first.DomainEvents);

        foreach (var id in new[] { Guid.Empty, Other })
        {
            var earlier = Message("recipient", id);
            earlier.MarkRead();
            var later = Message("another", id);
            Assert.NotSame(earlier, later);
            Assert.Equal(id, earlier.Id);
            Assert.Equal(id, later.Id);
            Assert.Equal("recipient", earlier.UserId);
            Assert.Equal("another", later.UserId);
            Assert.NotNull(earlier.ReadAtUtc);
            Assert.Null(later.ReadAtUtc);
        }
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", null)]
    [InlineData("  ", "\t")]
    [InlineData(" العربية ", " /not a URL ? ")]
    public void Text_is_preserved_exactly_including_arbitrary_owners_and_links(string? body, string? link)
    {
        var message = Notification.Create(" user 7 ", " تنبيه ", " Notice ", body, link, "\tsource\n", null);
        Assert.Equal(" user 7 ", message.UserId);
        Assert.Equal(" تنبيه ", message.Type);
        Assert.Equal(" Notice ", message.Title);
        Assert.Equal(body, message.Body);
        Assert.Equal(link, message.Link);
        Assert.Equal("\tsource\n", message.Source);
    }

    [Fact]
    public void Storage_length_limits_do_not_truncate_or_reject_domain_values()
    {
        var message = Notification.Create(new string('u', 65), new string('t', 65), new string('n', 257),
            new string('b', 1025), new string('l', 513), new string('s', 65), null);
        Assert.Equal(new string('u', 65), message.UserId);
        Assert.Equal(new string('t', 65), message.Type);
        Assert.Equal(new string('n', 257), message.Title);
        Assert.Equal(new string('b', 1025), message.Body);
        Assert.Equal(new string('l', 513), message.Link);
        Assert.Equal(new string('s', 65), message.Source);
    }

    [Theory]
    [InlineData(0, "userId")]
    [InlineData(1, "type")]
    [InlineData(2, "title")]
    [InlineData(3, "source")]
    public void Invalid_required_fields_fail_before_metadata_in_argument_order(int index, string parameter)
    {
        var probe = new FaultingMetadata();
        foreach (var invalid in new[] { null, "", "  ", "\u2003\t\u00a0" })
        {
            string[] text = ["owner", "kind", "heading", "source"];
            text[index] = invalid!;
            Notification Create() => Notification.Create(text[0], text[1], text[2], null, null, text[3], probe);
            void CheckFailure()
            {
                if (invalid is null)
                    Assert.Throws<ArgumentNullException>(parameter, Create);
                else
                    Assert.Throws<ArgumentException>(parameter, Create);
                Assert.False(probe.Accessed);
            }

            CheckFailure();
            for (var later = index + 1; later < text.Length; later++)
                text[later] = string.Empty;
            CheckFailure();
        }
    }

    [Fact]
    public void Metadata_is_a_default_json_snapshot_with_runtime_types_and_escaping()
    {
        var mutable = new List<int> { 41, 7 };
        object[] values =
        [
            "{\"looksLike\":true}", 17, true, new[] { "one", "two" },
            new { MixedCase = new { NullMember = (string?)null, EscapedText = "<'&>\nالعربية" }, mutable }
        ];
        var expected = values.Select(value => JsonSerializer.Serialize(value)).ToArray();
        var captured = values.Select(value => Notification.Create("a", "b", "c", null, null, "d", value)).ToArray();
        mutable.Add(99);
        Assert.Equal(expected, captured.Select(m => m.MetadataJson));
        Assert.All(captured, message => Assert.Empty(message.DomainEvents));
    }

    [Fact]
    public void Serializer_failures_escape_and_leave_existing_notifications_unchanged()
    {
        var prior = Message("recipient");
        var payload = Payload(prior);
        var cycle = new List<object>();
        cycle.Add(cycle);
        Assert.Throws<JsonException>(() => Notification.Create("a", "b", "c", null, null, "d", cycle));
        Assert.Throws<NotSupportedException>(() => Notification.Create("a", "b", "c", null, null, "d", typeof(string)));
        Assert.Equal(payload, Payload(prior));
        Assert.Null(prior.ReadAtUtc);
        Assert.Empty(prior.DomainEvents);
    }

    [Fact]
    public void Creation_follows_metadata_capture_and_acknowledgment_is_a_single_utc_transition()
    {
        var probe = new TimedMetadata();
        var before = DateTime.UtcNow;
        var message = Notification.Create("a", "b", "c", "body", "link", "d", probe);
        var after = DateTime.UtcNow;
        Assert.InRange(probe.Observed, before, after);
        Assert.InRange(message.CreatedAtUtc, probe.Observed, after);
        Assert.Equal(DateTimeKind.Utc, message.CreatedAtUtc.Kind);
        Assert.Null(message.ReadAtUtc);
        Assert.Empty(message.DomainEvents);
        var initial = Payload(message);
        var start = DateTime.UtcNow;
        message.MarkRead();
        var finish = DateTime.UtcNow;
        var first = Assert.IsType<DateTime>(message.ReadAtUtc);
        Assert.InRange(first, start, finish);
        Assert.Equal(DateTimeKind.Utc, first.Kind);
        Assert.Equal(initial, Payload(message));
        Assert.Empty(message.DomainEvents);
        message.MarkRead();
        Assert.Equal(first, message.ReadAtUtc);
        Assert.Equal(initial, Payload(message));
        Assert.Empty(message.DomainEvents);
    }

    internal sealed class FaultingMetadata
    {
        [JsonIgnore] public bool Accessed { get; private set; }
        public string Value
        {
            get
            {
                Accessed = true;
                throw new InvalidOperationException("Metadata should not be inspected.");
            }
        }
    }

    internal sealed class TimedMetadata
    {
        [JsonIgnore] public DateTime Observed { get; private set; }
        public DateTime Value => Observed = DateTime.UtcNow;
    }

    private static Notification Message(string recipient, Guid? id = null) =>
        Notification.Create(recipient, "inbox", "Duplicate title", "Body", "/inbox", "test", new { Count = 3 }, id);

    private static object Payload(Notification m) =>
        new { m.Id, m.UserId, m.Type, m.Title, m.Body, m.Link, m.Source, m.MetadataJson, m.CreatedAtUtc };

    [Fact]
    public void Handlers_have_required_typed_dependencies_and_defer_access_until_handling()
    {
        CheckHandler<GetUnreadCountQueryHandler, GetUnreadCountQuery>("query");
        CheckHandler<MarkAllNotificationsReadCommandHandler, MarkAllNotificationsReadCommand>("cmd");
        IQueryHandler<GetUnreadCountQuery, int> count = new GetUnreadCountQueryHandler(db: null!, currentUser: null!);
        ICommandHandler<MarkAllNotificationsReadCommand, int> mark = new MarkAllNotificationsReadCommandHandler(db: null!, currentUser: null!);
        Assert.NotNull(count);
        Assert.NotNull(mark);
    }

    private static void CheckHandler<THandler, TRequest>(string requestName)
    {
        var handler = typeof(THandler);
        Assert.True(handler.IsSealed);
        var ctor = Assert.Single(handler.GetConstructors()).GetParameters();
        Assert.Equal(new[] { "db", "currentUser" }, ctor.Select(p => p.Name));
        Assert.Equal(new[] { typeof(NotificationsDbContext), typeof(ICurrentUser) }, ctor.Select(p => p.ParameterType));
        var handle = Assert.Single(handler.GetMethods(BindingFlags.Instance | BindingFlags.Public), m => m.Name == "Handle");
        Assert.Equal(typeof(ValueTask<int>), handle.ReturnType);
        var args = handle.GetParameters();
        Assert.Equal(new[] { requestName, "cancellationToken" }, args.Select(p => p.Name));
        Assert.Equal(new[] { typeof(TRequest), typeof(CancellationToken) }, args.Select(p => p.ParameterType));
        var nullable = new NullabilityInfoContext();
        Assert.All(ctor.Concat(args), p =>
        {
            Assert.False(p.IsOptional);
            Assert.Equal(NullabilityState.NotNull, nullable.Create(p).ReadState);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Guards_precede_cancellation_and_all_database_access(bool update)
    {
        var offline = new OfflineConnection();
        var commands = new CommandProbe();
        await using var db = PostgreSql(North, offline, commands);
        var current = new Caller(Guid.Empty);
        var query = new GetUnreadCountQueryHandler(db, current);
        var bulk = new MarkAllNotificationsReadCommandHandler(db, current);
        Assert.Equal(0, current.Lookups);

        var canceled = new CancellationToken(canceled: true);
        async Task<int> Missing() => update
            ? await bulk.Handle(null!, canceled).ConfigureAwait(true)
            : await query.Handle(null!, canceled).ConfigureAwait(true);
        await Assert.ThrowsAsync<ArgumentNullException>(update ? "cmd" : "query", Missing);
        Assert.Equal(0, current.Lookups);

        Task<int> Invoke() => update
            ? bulk.Handle(new MarkAllNotificationsReadCommand(), canceled).AsTask()
            : query.Handle(new GetUnreadCountQuery(), canceled).AsTask();

        var identityFailure = new FormatException("Malformed user identifier.");
        current.Failure = identityFailure;
        Assert.Same(identityFailure, await Assert.ThrowsAsync<FormatException>(Invoke));
        Assert.Equal(1, current.Lookups);
        current.Failure = null;
        var denied = await Assert.ThrowsAsync<UnauthorizedException>(Invoke);
        Assert.Equal("no current user", denied.Message);
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("Error.NoCurrentUser", denied.MessageKey);
        Assert.Null(denied.ResourceSource);
        Assert.Empty(denied.MessageArgs);
        Assert.Empty(denied.ErrorMessages);
        Assert.Equal(2, current.Lookups);
        Assert.Equal(0, offline.Opens);
        Assert.Empty(commands.Seen);
    }

    private sealed class Caller(Guid id) : ICurrentUser
    {
        public Guid Id { get; set; } = id;
        public Exception? Failure { get; set; }
        public int Lookups { get; private set; }

        public Guid GetUserId()
        {
            Lookups++;
            if (Failure is not null)
                throw Failure;
            return Id;
        }

        private static InvalidOperationException Unexpected() => new("Only the caller identifier is needed.");
        public string? Name => throw Unexpected();
        public string? GetUserEmail() => throw Unexpected();
        public string? GetTenant() => throw Unexpected();
        public bool IsAuthenticated() => throw Unexpected();
        public bool IsInRole(string role) => throw Unexpected();
        public IEnumerable<Claim>? GetUserClaims() => throw Unexpected();
    }

    private static NotificationsDbContext Context(string tenant, DbContextOptions<NotificationsDbContext> options) =>
        new(new StaticMultiTenantContextAccessor<AppTenantInfo>(new AppTenantInfo(tenant, tenant)),
            options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());

    private static NotificationsDbContext PostgreSql(string tenant, OfflineConnection offline, CommandProbe commands) =>
        Context(tenant, new DbContextOptionsBuilder<NotificationsDbContext>()
            .UseNpgsql().AddInterceptors(offline, commands).Options);

    [Fact]
    public async Task Mapped_inbox_has_a_shadow_tenant_and_preserves_historical_reads()
    {
        await using var db = PostgreSql(North, new OfflineConnection(), new CommandProbe());
        var entity = db.Model.FindEntityType(typeof(Notification));
        Assert.NotNull(entity);
        Assert.Equal("notifications", entity.GetSchema());
        Assert.Equal("Notifications", entity.GetTableName());
        var key = entity.FindPrimaryKey();
        Assert.NotNull(key);
        Assert.Equal("Id", Assert.Single(key.Properties).Name);
        var tenant = entity.FindProperty("TenantId");
        Assert.NotNull(tenant);
        Assert.True(tenant.IsShadowProperty());
        Assert.False(tenant.IsNullable);
        Assert.Equal(typeof(string), tenant.ClrType);
        var read = entity.FindProperty("ReadAtUtc");
        Assert.NotNull(read);
        Assert.True(read.IsNullable);
        var created = entity.FindProperty("CreatedAtUtc");
        Assert.NotNull(created);
        Assert.False(created.IsNullable);
        var index = Assert.Single(entity.GetIndexes(), i => i.GetDatabaseName() == "IX_Notifications_User_Read_Created");
        Assert.Equal(new[] { "UserId", "ReadAtUtc", "CreatedAtUtc" }, index.Properties.Select(p => p.Name));

        var existing = Message(Owner.ToString("D"));
        db.Entry(existing).Property(e => e.ReadAtUtc).CurrentValue = Historical;
        var before = Payload(existing);
        existing.MarkRead();
        Assert.Equal(Historical, existing.ReadAtUtc);
        Assert.Equal(before, Payload(existing));
        Assert.Empty(existing.DomainEvents);
    }

    // Observe the actual EF terminal operation while ensuring no socket is opened.
    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public int Opens { get; private set; }

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            Opens++;
            return ValueTask.FromResult(InterceptionResult.Suppress());
        }

        public override InterceptionResult ConnectionOpening(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
            throw new InvalidOperationException("Unexpected synchronous database access.");
    }

    private sealed record Statement(string Sql, IReadOnlyDictionary<string, object?> Values, bool Reader, CancellationToken Token);

    private sealed class CommandProbe : DbCommandInterceptor
    {
        public List<Statement> Seen { get; } = [];
        public InvalidOperationException Failure { get; } = new("Stopped at the provider boundary.");

        private InvalidOperationException Capture(DbCommand command, bool reader, CancellationToken token)
        {
            Seen.Add(new Statement(command.CommandText,
                command.Parameters.Cast<DbParameter>().ToDictionary(p => p.ParameterName.TrimStart('@', ':'), p => p.Value),
                reader, token));
            return Failure;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default) => throw Capture(command, true, cancellationToken);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default) => throw Capture(command, false, cancellationToken);
    }

    [Theory]
    [InlineData(true, North)]
    [InlineData(false, North)]
    [InlineData(true, South)]
    [InlineData(false, South)]
    public async Task PostgreSql_terminal_command_carries_exact_scope_token_and_provider_failure(bool update, string tenant)
    {
        var offline = new OfflineConnection();
        var commands = new CommandProbe();
        await using var db = PostgreSql(tenant, offline, commands);
        var caller = new Caller(Owner);
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Task<int> Send() => update
            ? new MarkAllNotificationsReadCommandHandler(db, caller).Handle(new(), scope.Token).AsTask()
            : new GetUnreadCountQueryHandler(db, caller).Handle(new(), scope.Token).AsTask();

        var before = DateTime.UtcNow;
        Assert.Same(commands.Failure, await Assert.ThrowsAsync<InvalidOperationException>(Send));
        var after = DateTime.UtcNow;
        Assert.Equal(1, caller.Lookups);
        Assert.Equal(1, offline.Opens);
        var statement = Assert.Single(commands.Seen);
        Assert.Equal(!update, statement.Reader);
        Assert.Equal(scope.Token, statement.Token);
        var sql = Regex.Replace(statement.Sql, @"\s+", " ").Trim();
        var where = sql.IndexOf(" WHERE ", StringComparison.OrdinalIgnoreCase);
        Assert.True(where > 0, sql);
        var predicate = sql[where..];
        Assert.Contains("notifications.\"Notifications\"", sql, StringComparison.Ordinal);
        Assert.Contains("\"ReadAtUtc\" IS NULL", predicate, StringComparison.Ordinal);
        Assert.DoesNotContain(" OR ", predicate, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" LIMIT ", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" ORDER BY ", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(tenant, BoundValue(statement, predicate, "TenantId"));
        Assert.Equal(Owner.ToString("D"), BoundValue(statement, predicate, "UserId"));
        if (update)
        {
            Assert.StartsWith("UPDATE ", sql, StringComparison.Ordinal);
            Assert.Matches(@" SET ""ReadAtUtc""\s*=\s*@\w+ WHERE ", sql);
            var stamp = Assert.IsType<DateTime>(BoundValue(statement, sql[..where], "ReadAtUtc"));
            Assert.Equal(DateTimeKind.Utc, stamp.Kind);
            Assert.InRange(stamp, before, after);
        }
        else
        {
            Assert.Matches(@"(?i)^SELECT count\(\*\)(::\w+)? FROM ", sql);
        }
        Assert.Empty(db.ChangeTracker.Entries());
    }

    private static object? BoundValue(Statement statement, string clause, string column)
    {
        var match = Regex.Match(clause, $@"""{column}""\s*=\s*@(\w+)");
        Assert.True(match.Success, clause);
        return statement.Values[match.Groups[1].Value];
    }

    private static NotificationsDbContext Relational(SqliteConnection connection, string tenant) =>
        Context(tenant, new DbContextOptionsBuilder<NotificationsDbContext>().UseSqlite(connection).Options);

    private static Task<Dictionary<Guid, Notification>> Snapshot(NotificationsDbContext db, CancellationToken token) =>
        db.Notifications.AsNoTracking().ToDictionaryAsync(n => n.Id, token);

    private static void AssertEffects(Dictionary<Guid, Notification> original, Dictionary<Guid, Notification> current,
        HashSet<Guid> changed, DateTime? readAt)
    {
        Assert.Equal(original.Keys.Order(), current.Keys.Order());
        foreach (var (id, previous) in original)
        {
            var actual = current[id];
            Assert.Equal(Payload(previous), Payload(actual));
            Assert.Equal(changed.Contains(id) ? readAt : previous.ReadAtUtc, actual.ReadAtUtc);
            Assert.Empty(actual.DomainEvents);
        }
    }

    [Fact]
    public async Task Shared_table_isolates_tenants_exact_owner_text_and_the_first_acknowledgment()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        await using var north = Relational(connection, North);
        await using var south = Relational(connection, South);
        await north.Database.EnsureCreatedAsync(token);

        var recipient = Owner.ToString("D");
        var first = Message(recipient);
        var second = Message(recipient);
        var historical = Message(recipient);
        north.Notifications.AddRange(first, second, historical,
            Message(Other.ToString("D"), Owner), Message(Other.ToString("D")), Message(Other.ToString("D")),
            Message(recipient.ToUpperInvariant()), Message(Owner.ToString("N")), Message(" " + recipient + " "),
            Message(Guid.Empty.ToString("D")), Message("not-a-guid"));
        north.Entry(historical).Property(n => n.ReadAtUtc).CurrentValue = Historical;
        await north.SaveChangesAsync(token);
        north.ChangeTracker.Clear();
        south.Notifications.AddRange(Enumerable.Range(0, 4).Select(_ => Message(recipient)));
        await south.SaveChangesAsync(token);
        south.ChangeTracker.Clear();

        var northBefore = await Snapshot(north, token);
        var southBefore = await Snapshot(south, token);
        Assert.Equal(11, northBefore.Count);
        Assert.Equal(4, southBefore.Count);
        Assert.Equal(Historical, northBefore[historical.Id].ReadAtUtc);

        var caller = new Caller(Owner);
        var count = new GetUnreadCountQueryHandler(north, caller);
        var bulk = new MarkAllNotificationsReadCommandHandler(north, caller);
        var southCount = new GetUnreadCountQueryHandler(south, caller);
        Assert.Equal(2, await count.Handle(new(), token));
        Assert.Equal(4, await southCount.Handle(new(), token));
        caller.Id = Other;
        Assert.Equal(3, await count.Handle(new(), token));
        caller.Id = Owner;
        var start = DateTime.UtcNow;
        Assert.Equal(2, await bulk.Handle(new(), token));
        var finish = DateTime.UtcNow;
        Assert.Equal(0, await count.Handle(new(), token));
        Assert.Equal(0, await bulk.Handle(new(), token));
        Assert.Equal(4, await southCount.Handle(new(), token));
        caller.Id = Other;
        Assert.Equal(3, await count.Handle(new(), token));
        Assert.Equal(8, caller.Lookups);
        Assert.Empty(north.ChangeTracker.Entries());
        Assert.Empty(south.ChangeTracker.Entries());

        var northAfter = await Snapshot(north, token);
        var timestamp = Assert.IsType<DateTime>(northAfter[first.Id].ReadAtUtc);
        Assert.InRange(timestamp, start, finish);
        AssertEffects(northBefore, northAfter, new HashSet<Guid> { first.Id, second.Id }, timestamp);
        AssertEffects(southBefore, await Snapshot(south, token), new HashSet<Guid>(), null);

        Assert.Equal(3, await bulk.Handle(new(), token));
        Assert.Equal(0, await count.Handle(new(), token));
        caller.Id = Guid.Empty;
        Task<int> EmptyCount() => count.Handle(new(), token).AsTask();
        Task<int> EmptyBulk() => bulk.Handle(new(), token).AsTask();
        await Assert.ThrowsAsync<UnauthorizedException>(EmptyCount);
        await Assert.ThrowsAsync<UnauthorizedException>(EmptyBulk);
        var final = await Snapshot(north, token);
        var zero = Assert.Single(final.Values, m => m.UserId == Guid.Empty.ToString("D"));
        Assert.Null(zero.ReadAtUtc);
        Assert.Equal(timestamp, final[first.Id].ReadAtUtc);
        Assert.Equal(Historical, final[historical.Id].ReadAtUtc);
        AssertEffects(southBefore, await Snapshot(south, token), new HashSet<Guid>(), null);
    }

    [Fact]
    public async Task Empty_repeat_large_and_new_delivery_results_follow_persisted_rows_without_a_page_limit()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        await using var db = Relational(connection, North);
        await db.Database.EnsureCreatedAsync(token);
        var caller = new Caller(Owner);
        var count = new GetUnreadCountQueryHandler(db, caller);
        var bulk = new MarkAllNotificationsReadCommandHandler(db, caller);
        Assert.Equal(0, await count.Handle(new(), token));
        Assert.Equal(0, await bulk.Handle(new(), token));

        var recipient = Owner.ToString("D");
        var batch = Enumerable.Range(0, 203).Select(_ => Message(recipient)).ToList();
        db.Notifications.AddRange(batch);
        db.Entry(batch[0]).Property(n => n.CreatedAtUtc).CurrentValue = Historical;
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        Assert.Equal(203, await count.Handle(new(), token));
        Assert.Equal(203, await bulk.Handle(new(), token));
        Assert.Equal(0, await count.Handle(new(), token));
        Assert.Equal(0, await bulk.Handle(new(), token));
        var original = await Snapshot(db, token);
        var timestamp = Assert.Single(original.Values.Select(n => n.ReadAtUtc).Distinct());
        Assert.NotNull(timestamp);

        var fresh = Notification.Create(recipient, "second-kind", "Other title", null, null, "another-source", null);
        db.Notifications.Add(fresh);
        Assert.Equal(0, await count.Handle(new(), token));
        Assert.Equal(0, await bulk.Handle(new(), token));
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        Assert.Equal(1, await count.Handle(new(), token));
        Assert.Equal(1, await bulk.Handle(new(), token));
        Assert.Equal(0, await count.Handle(new(), token));
        var final = await Snapshot(db, token);
        Assert.NotNull(final[fresh.Id].ReadAtUtc);
        Assert.True(final.Remove(fresh.Id));
        AssertEffects(original, final, new HashSet<Guid>(), null);
    }

    [Fact]
    public async Task Bulk_is_transactional_without_flushing_pending_changes_or_refreshing_tracked_instances()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        await using var db = Relational(connection, North);
        await db.Database.EnsureCreatedAsync(token);
        var recipient = Owner.ToString("D");
        var stale = Message(recipient);
        var edited = Message(recipient);
        db.Notifications.AddRange(stale, edited);
        await db.SaveChangesAsync(token);
        var original = await Snapshot(db, token);
        var pending = Message(Other.ToString("D"));
        db.Notifications.Add(pending);
        db.Entry(edited).Property(m => m.ReadAtUtc).CurrentValue = Historical;
        var caller = new Caller(Owner);
        var count = new GetUnreadCountQueryHandler(db, caller);
        var bulk = new MarkAllNotificationsReadCommandHandler(db, caller);
        using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(true);
        Assert.Equal(2, await count.Handle(new(), token));
        Assert.Equal(2, await bulk.Handle(new(), token));
        Assert.Equal(0, await count.Handle(new(), token));
        Assert.Same(transaction, db.Database.CurrentTransaction);
        Assert.Null(stale.ReadAtUtc);
        Assert.Equal(Historical, edited.ReadAtUtc);
        Assert.Equal(EntityState.Unchanged, db.Entry(stale).State);
        Assert.Equal(EntityState.Modified, db.Entry(edited).State);
        Assert.Equal(EntityState.Added, db.Entry(pending).State);
        var persisted = await Snapshot(db, token);
        var stamp = Assert.IsType<DateTime>(persisted[stale.Id].ReadAtUtc);
        Assert.NotEqual(Historical, stamp);
        AssertEffects(original, persisted, original.Keys.ToHashSet(), stamp);
        await transaction.RollbackAsync(token);
        Assert.Equal(2, await count.Handle(new(), token));
        AssertEffects(original, await Snapshot(db, token), new HashSet<Guid>(), null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Valid_owner_cancellation_propagates_and_leaves_persisted_rows_unchanged(bool update)
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        await using var db = Relational(connection, North);
        await db.Database.EnsureCreatedAsync(token);
        db.Notifications.Add(Message(Owner.ToString("D")));
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        var original = await Snapshot(db, token);
        var caller = new Caller(Owner);
        var canceled = new CancellationToken(canceled: true);
        Task<int> Invoke() => update
            ? new MarkAllNotificationsReadCommandHandler(db, caller).Handle(new(), canceled).AsTask()
            : new GetUnreadCountQueryHandler(db, caller).Handle(new(), canceled).AsTask();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(Invoke);
        Assert.Equal(1, caller.Lookups);
        AssertEffects(original, await Snapshot(db, token), new HashSet<Guid>(), null);
    }
}
