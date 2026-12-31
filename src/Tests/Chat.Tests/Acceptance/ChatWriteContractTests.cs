using System.Net;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Channels.UpdateChannel;
using GhaylStack.Modules.Chat.Localization;
using Mediator;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Chat.Tests.Acceptance;

public sealed class ChatWriteContractTests
{
    private static readonly Guid Editor = new("a001b002-4101-4101-8101-000000000001");
    private static readonly string Subject = Editor.ToString("D");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Missing_command_and_identity_fail_before_cancellation_or_database_access()
    {
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stopped.CancelAsync();
        var user = Substitute.For<ICurrentUser>();
        var handler = new UpdateChannelCommandHandler(db: null!, currentUser: user);
        await Assert.ThrowsAsync<ArgumentNullException>("cmd",
            () => ApplyAsync(handler, null!, stopped.Token));
        Assert.Empty(user.ReceivedCalls());
        var invalid = new UpdateChannelCommand(Guid.Empty, "", null, false);
        var denied = await Assert.ThrowsAsync<UnauthorizedException>(
            () => ApplyAsync(handler, invalid, stopped.Token));
        CheckError(denied, HttpStatusCode.Unauthorized, "no current user", "Error.NoCurrentUser", null);
        Assert.Equal(nameof(ICurrentUser.GetUserId), Assert.Single(user.ReceivedCalls()).GetMethodInfo().Name);

        var failure = new InvalidOperationException("identity unavailable");
        user.GetUserId().Returns<Guid>(_ => throw failure);
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ApplyAsync(handler, invalid, stopped.Token));
        Assert.Same(failure, actual);
    }

    [Fact]
    public async Task Missing_archived_unjoined_and_other_tenant_channels_are_indistinguishable_before_rename()
    {
        await using var store = new SqliteConnection("Data Source=:memory:");
        var archived = ChatChannel.CreateChannel("Retired", null, false, Subject);
        archived.Archive(Subject);
        var unjoined = ChatChannel.CreateChannel("Visible", null, false, "another");
        await SeedAsync(store, archived, unjoined);
        var remote = ChatChannel.CreateChannel("Elsewhere", null, true, Subject);
        await using var tenant = Context(store, "elsewhere");
        tenant.Channels.Add(remote);
        await tenant.SaveChangesAsync(Token);

        var writes = new WriteObserver();
        await using var request = Context(store, observer: writes);
        var handler = new UpdateChannelCommandHandler(request, Caller());
        foreach (var key in new[] { Guid.Empty, archived.Id, unjoined.Id, remote.Id })
        {
            var missing = await Assert.ThrowsAsync<NotFoundException>(
                () => ApplyAsync(handler, new(key, null!, null, true), Token));
            CheckMissing(missing);
        }
        Assert.Empty(request.ChangeTracker.Entries());
        Assert.Equal(0, writes.Attempts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_existing_tracked_admin_cannot_override_persisted_revocation_or_demotion(bool remove)
    {
        await using var store = new SqliteConnection("Data Source=:memory:");
        var room = ChatChannel.CreateChannel("Shared", null, false, "owner");
        room.AddMember(Subject, "owner", ChannelMemberRole.Admin);
        await SeedAsync(store, room);
        var writes = new WriteObserver();
        await using var request = Context(store, observer: writes);
        var stale = await request.Channels.AsTracking().SingleAsync(Token);
        await using var change = Context(store);
        var current = await change.Channels.SingleAsync(Token);
        if (remove)
            current.RemoveMember(Subject, "owner");
        else
            current.Members.Single(m => m.UserId == Subject).Promote(ChannelMemberRole.Member);
        await change.SaveChangesAsync(Token);

        Assert.Equal(ChannelMemberRole.Admin, stale.Members.Single(m => m.UserId == Subject).Role);
        var handler = new UpdateChannelCommandHandler(request, Caller());
        var invalid = new UpdateChannelCommand(room.Id, " ", null, true);
        if (remove)
        {
            CheckMissing(await Assert.ThrowsAsync<NotFoundException>(() => ApplyAsync(handler, invalid, Token)));
        }
        else
        {
            var denied = await Assert.ThrowsAsync<ForbiddenException>(() => ApplyAsync(handler, invalid, Token));
            CheckError(denied, HttpStatusCode.Forbidden, "Channel admin role required.",
                "Chat.ChannelAdminRoleRequired", typeof(ChatResources));
        }
        Assert.Equal("Shared", stale.Name);
        Assert.False(stale.IsPrivate);
        Assert.Equal(0, writes.Attempts);
        Assert.False(request.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Cancellation_blocks_loading_and_invalid_renames_leave_privacy_and_timestamps_untouched()
    {
        await using var store = new SqliteConnection("Data Source=:memory:");
        var room = ChatChannel.CreateChannel("Original", "Details", false, Subject);
        var group = ChatChannel.CreateGroupDm([Subject, "b", "c"], Subject);
        await SeedAsync(store, room, group);
        var writes = new WriteObserver();
        await using var request = Context(store, observer: writes);
        var handler = new UpdateChannelCommandHandler(request, Caller());
        var invalid = new UpdateChannelCommand(room.Id, "\u3000", "Changed", true);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stopped.CancelAsync();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ApplyAsync(handler, invalid, stopped.Token));
        Assert.Equal(stopped.Token, cancellation.CancellationToken);
        Assert.Empty(request.ChangeTracker.Entries());

        await Assert.ThrowsAsync<ArgumentException>("name", () => ApplyAsync(handler, invalid, Token));
        var unchanged = Assert.Single(request.Channels.Local);
        Assert.Equal("Original", unchanged.Name);
        Assert.Equal("Details", unchanged.Description);
        Assert.False(unchanged.IsPrivate);
        Assert.Null(unchanged.UpdatedAtUtc);
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ApplyAsync(handler, invalid with { ChannelId = group.Id, IsPrivate = false }, Token));
        Assert.Equal("Only a named channel can change its details or privacy.", refusal.Message);
        Assert.True(request.Channels.Local.Single(c => c.Id == group.Id).IsPrivate);
        Assert.False(request.ChangeTracker.HasChanges());
        Assert.Empty(request.ChangeTracker.Entries<ChannelMember>());
        Assert.Equal(0, writes.Attempts);
    }

    [Fact]
    public async Task One_async_save_updates_a_tracked_channel_and_pending_work_even_when_zero_is_reported()
    {
        await using var store = new SqliteConnection("Data Source=:memory:");
        var room = ChatChannel.CreateChannel("Draft", null, false, Subject);
        await SeedAsync(store, room);
        var writes = new WriteObserver();
        await using var request = Context(store, observer: writes);
        request.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
        var pending = ChatChannel.CreateChannel("Separate", null, false, Subject);
        request.Channels.Add(pending);
        var caller = Caller();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var handler = new UpdateChannelCommandHandler(request, caller);
        var update = new UpdateChannelCommand(room.Id, "  \U00010400 / فريق  E\u0301X ", "  details  ", true);
        var answer = await handler.Handle(cmd: update, cancellationToken: deadline.Token);
        Assert.Equal(Unit.Value, answer);
        Assert.Equal(1, writes.Attempts);
        Assert.Equal(1, writes.Completions);
        Assert.Equal(deadline.Token, writes.ObservedToken);
        Assert.Equal(nameof(ICurrentUser.GetUserId), Assert.Single(caller.ReceivedCalls()).GetMethodInfo().Name);
        var tracked = request.Channels.Local.Single(c => c.Id == room.Id);
        Assert.Empty(tracked.Members);
        Assert.Empty(tracked.DomainEvents);
        Assert.Equal(DateTimeKind.Utc, tracked.UpdatedAtUtc?.Kind);
        Assert.False(request.ChangeTracker.HasChanges());

        await using var read = Context(store);
        Assert.True(await read.Channels.AnyAsync(c => c.Id == pending.Id, Token));
        var stored = await read.Channels.SingleAsync(c => c.Id == room.Id, Token);
        Assert.Equal("\U00010400 / فريق  E\u0301X", stored.Name);
        Assert.Equal("\U00010428-فريق-e-x", stored.Slug);
        Assert.Equal("details", stored.Description);
        Assert.True(stored.IsPrivate);
        Assert.NotNull(stored.UpdatedAtUtc);
        Assert.Null(stored.LastMessageAtUtc);
        Assert.Equal(Subject, Assert.Single(stored.Members).UserId);
    }

    [Fact]
    public async Task A_slug_conflict_keeps_both_proposed_changes_tracked_and_neither_change_durable()
    {
        await using var store = new SqliteConnection("Data Source=:memory:");
        var original = ChatChannel.CreateChannel("Before", null, false, Subject);
        await SeedAsync(store, original, ChatChannel.CreateChannel("In use", null, false, Subject));
        var writes = new WriteObserver();
        await using var request = Context(store, observer: writes);
        var handler = new UpdateChannelCommandHandler(request, Caller());
        var error = await Assert.ThrowsAsync<DbUpdateException>(
            () => ApplyAsync(handler, new(original.Id, " IN / use ", " new ", true), Token));
        Assert.Equal(19, Assert.IsType<SqliteException>(error.InnerException).SqliteErrorCode);
        Assert.Equal(1, writes.Attempts);
        Assert.Equal(0, writes.Completions);
        var proposed = Assert.Single(request.ChangeTracker.Entries<ChatChannel>());
        Assert.Equal(EntityState.Modified, proposed.State);
        Assert.Equal("in-use", proposed.Entity.Slug);
        Assert.Equal("new", proposed.Entity.Description);
        Assert.True(proposed.Entity.IsPrivate);
        await using var read = Context(store);
        var stored = await read.Channels.SingleAsync(c => c.Id == original.Id, Token);
        Assert.Equal("Before", stored.Name);
        Assert.Null(stored.Description);
        Assert.Null(stored.UpdatedAtUtc);
        Assert.False(stored.IsPrivate);
    }

    [Fact]
    public async Task Direct_pairs_and_reactions_round_trip_in_their_own_tenant_and_keep_scoped_unique_indexes()
    {
        await using var store = new SqliteConnection("Data Source=:memory:");
        var local = ChatChannel.CreateDirect("actor", "peer");
        await SeedAsync(store, local);
        await using var writer = Context(store);
        var message = Message.Create(local.Id, "actor", "test");
        var reaction = Assert.IsType<MessageReaction>(message.AddReaction("peer", "  🌱  "));
        writer.Messages.Add(message);
        await writer.SaveChangesAsync(Token);

        await using var other = Context(store, "elsewhere");
        var opposite = ChatChannel.CreateDirect("peer", "actor");
        other.Channels.Add(opposite);
        await other.SaveChangesAsync(Token);
        Assert.Equal(opposite.Id, (await other.Channels.SingleAsync(Token)).Id);
        Assert.Empty(await other.Set<MessageReaction>().ToListAsync(Token));

        await using var read = Context(store);
        var pair = await read.Channels.SingleAsync(Token);
        Assert.Equal(local.Id, pair.Id);
        Assert.Equal(opposite.DirectKey, pair.DirectKey);
        var loaded = Assert.Single((await read.Messages.SingleAsync(Token)).Reactions);
        Assert.Equal((reaction.Id, message.Id, "peer", "🌱"), (loaded.Id, loaded.MessageId, loaded.UserId, loaded.Emoji));
        var index = Assert.Single(read.Model.FindEntityType(typeof(MessageReaction))!.GetIndexes(), i => i.IsUnique);
        Assert.Equal("UX_MessageReactions_Message_User_Emoji", index.GetDatabaseName());
        Assert.Equal(["MessageId", "UserId", "Emoji", "TenantId"], index.Properties.Select(p => p.Name));
        var table = StoreObjectIdentifier.Create(index.DeclaringEntityType, StoreObjectType.Table);
        Assert.True(table.HasValue);
        var user = Assert.IsAssignableFrom<IReadOnlyProperty>(index.Properties[1]);
        var emoji = Assert.IsAssignableFrom<IReadOnlyProperty>(index.Properties[2]);
        Assert.Equal(64, user.GetMaxLength(table.Value));
        Assert.Equal(64, emoji.GetMaxLength(table.Value));
        read.Set<MessageReaction>().Add(MessageReaction.Create(message.Id, "peer", "🌱"));
        await Assert.ThrowsAsync<DbUpdateException>(() => read.SaveChangesAsync(Token));
    }

    private static async Task ApplyAsync(UpdateChannelCommandHandler handler, UpdateChannelCommand command,
        CancellationToken cancellationToken) => await handler.Handle(command, cancellationToken);

    private static ICurrentUser Caller()
    {
        var identity = Substitute.For<ICurrentUser>();
        identity.GetUserId().Returns(Editor);
        return identity;
    }

    private static void CheckMissing(NotFoundException error) =>
        CheckError(error, HttpStatusCode.NotFound, "Channel not found.", "Chat.ChannelNotFound", typeof(ChatResources));

    private static void CheckError(CustomException error, HttpStatusCode status, string text, string key, Type? source)
    {
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(text, error.Message);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(source, error.ResourceSource);
        Assert.Null(error.InnerException);
        Assert.Empty(error.ErrorMessages);
        Assert.Empty(error.MessageArgs);
    }

    private static async Task SeedAsync(SqliteConnection connection, params ChatChannel[] channels)
    {
        await connection.OpenAsync(Token);
        await using var setup = Context(connection);
        await setup.Database.EnsureCreatedAsync(Token);
        setup.Channels.AddRange(channels);
        await setup.SaveChangesAsync(Token);
    }

    private static ChatDbContext Context(SqliteConnection connection, string scope = "local", WriteObserver? observer = null)
    {
        var selected = new AppTenantInfo(scope, scope) { ConnectionString = string.Empty };
        var tenant = new MultiTenantContext<AppTenantInfo>(selected);
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(tenant);
        accessor.MultiTenantContext.Returns(tenant);
        var settings = new DbContextOptionsBuilder<ChatDbContext>().UseSqlite(connection);
        if (observer is not null)
            settings.AddInterceptors(observer);
        return new ChatDbContext(accessor, settings.Options, Options.Create(new DatabaseOptions()),
            Substitute.For<IHostEnvironment>());
    }

    private sealed class WriteObserver : SaveChangesInterceptor
    {
        public int Attempts { get; private set; }
        public int Completions { get; private set; }
        public CancellationToken ObservedToken { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Attempts++;
            ObservedToken = cancellationToken;
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            Completions++;
            return ValueTask.FromResult(0);
        }
    }
}
