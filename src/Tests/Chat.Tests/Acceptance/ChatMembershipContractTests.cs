using System.Data.Common;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Domain.Events;
using GhaylStack.Modules.Chat.Features.v1.Channels.CreateChannel;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage;
using GhaylStack.Modules.Chat.Localization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Chat.Tests.Acceptance;

public sealed class ChatMembershipContractTests
{
    private static readonly Guid Creator = Guid.Parse("bfa6e333-12fa-4561-920d-c90be0ef47ab");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Materialization_constructors_are_private_and_start_with_unset_state()
    {
        var member = Materialize<ChannelMember>("ChannelId", "UserId", "Role", "JoinedAtUtc", "LastReadMessageId");
        Assert.Equal(Guid.Empty, member.ChannelId);
        Assert.Equal(string.Empty, member.UserId);
        Assert.Equal(ChannelMemberRole.Member, member.Role);
        Assert.Equal(default, member.JoinedAtUtc);
        Assert.Null(member.LastReadMessageId);
        Assert.Empty(member.DomainEvents);

        var attachment = Materialize<MessageAttachment>(
            "MessageId", "FileAssetId", "Url", "ContentType", "OriginalFileName", "SizeBytes");
        Assert.Equal(Guid.Empty, attachment.MessageId);
        Assert.Null(attachment.FileAssetId);
        Assert.Equal(string.Empty, attachment.Url);
        Assert.Equal(string.Empty, attachment.ContentType);
        Assert.Equal(string.Empty, attachment.OriginalFileName);
        Assert.Equal(0, attachment.SizeBytes);
        Assert.Empty(attachment.DomainEvents);
    }

    private static T Materialize<T>(params string[] persistedProperties) where T : BaseEntity<Guid>
    {
        var type = typeof(T);
        Assert.True(type.IsSealed && type.IsPublic);
        Assert.Empty(type.GetConstructors());
        var constructor = type.GetConstructor(
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance,
            binder: null, Type.EmptyTypes, modifiers: null);
        Assert.NotNull(constructor);
        Assert.True(constructor.IsPrivate);
        foreach (var name in persistedProperties)
        {
            var property = type.GetProperty(name);
            Assert.NotNull(property);
            Assert.True(property.GetMethod?.IsPublic);
            Assert.True(property.SetMethod?.IsPrivate);
        }

        var empty = Assert.IsType<T>(constructor.Invoke(null));
        Assert.Equal(Guid.Empty, empty.Id);
        return empty;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t \r\n\u2003\u00a0")]
    public void Member_factory_rejects_missing_subjects(string? subject)
    {
        RejectText(subject, "userId", () => ChannelMember.Create(Guid.Empty, subject!, ChannelMemberRole.Admin));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(73)]
    public void Member_factory_preserves_even_an_empty_channel_long_padded_subject_and_unnamed_role(int role)
    {
        var subject = "  عَلِيّ 三 É  " + new string('x', 65) + "\t";
        var before = DateTime.UtcNow;
        var member = ChannelMember.Create(channelId: Guid.Empty, userId: subject, role: (ChannelMemberRole)role);
        var other = ChannelMember.Create(Guid.Empty, subject, (ChannelMemberRole)role);
        var after = DateTime.UtcNow;

        Assert.NotSame(member, other);
        AssertFreshIds(member.Id, other.Id);
        foreach (var child in new[] { member, other })
        {
            Assert.Equal(Guid.Empty, child.ChannelId);
            Assert.Equal(subject, child.UserId);
            Assert.Equal((ChannelMemberRole)role, child.Role);
            Assert.Equal(DateTimeKind.Utc, child.JoinedAtUtc.Kind);
            Assert.InRange(child.JoinedAtUtc, before, after);
            Assert.Null(child.LastReadMessageId);
            Assert.Empty(child.DomainEvents);
        }
    }

    [Fact]
    public void Role_and_marker_changes_are_independent_visible_in_place_and_local_to_one_ordinal_subject()
    {
        var channel = ChatChannel.CreateChannel("Reviews", null, true, "alex");
        var liveMembers = channel.Members;
        var sibling = Assert.Single(liveMembers);
        var siblingSnapshot = sibling.ToDto();
        var child = channel.AddMember("Alex", "alex");
        var snapshot = child.ToDto();
        var updated = channel.UpdatedAtUtc;
        var events = channel.DomainEvents.ToArray();
        Assert.Same(child, liveMembers[1]);
        Assert.Equal(ChannelMemberRole.Member, child.Role);
        Assert.Equal(channel.Id, child.ChannelId);
        Assert.Empty(child.DomainEvents);
        Assert.Throws<InvalidOperationException>(() => channel.AddMember("Alex", "alex"));
        Assert.Throws<InvalidOperationException>(() => channel.MarkRead("ALEX", Guid.NewGuid()));

        var high = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var low = Guid.Parse("00000000-0000-0000-0000-000000000001");
        channel.MarkRead("Alex", high);
        Assert.Equal(high, child.LastReadMessageId);
        foreach (var role in new[] { ChannelMemberRole.Admin, ChannelMemberRole.Admin, (ChannelMemberRole)31, ChannelMemberRole.Member })
        {
            child.Promote(role: role);
            Assert.Equal(role, liveMembers[1].Role);
            Assert.Equal(high, child.LastReadMessageId);
        }

        child.Promote(ChannelMemberRole.Admin);
        foreach (var marker in new[] { high, low, low, Guid.Empty })
        {
            child.MarkRead(messageId: marker);
            Assert.Equal(marker, liveMembers[1].LastReadMessageId);
            Assert.Equal(ChannelMemberRole.Admin, child.Role);
            Assert.Equal(snapshot.Id, child.Id);
            Assert.Equal(channel.Id, child.ChannelId);
            Assert.Equal("Alex", child.UserId);
            Assert.Equal(snapshot.JoinedAtUtc, child.JoinedAtUtc);
            Assert.Empty(child.DomainEvents);
        }

        Assert.Equal(ChannelMemberRole.Member, snapshot.Role);
        Assert.Null(snapshot.LastReadMessageId);
        Assert.Equal(siblingSnapshot, sibling.ToDto());
        Assert.Equal(updated, channel.UpdatedAtUtc);
        Assert.Equal(events, channel.DomainEvents.ToArray());
    }

    [Fact]
    public void Admin_authority_tracks_role_changes_and_nonmembers_cannot_observe_a_private_channel()
    {
        var channel = ChatChannel.CreateChannel("Plans", null, true, "owner");
        var child = channel.AddMember("helper", "owner");
        Assert.Same(child, channel.RequireMember("helper"));
        var forbidden = Assert.Throws<ForbiddenException>(() => channel.RequireAdmin("helper"));
        Assert.Equal("Chat.ChannelAdminRoleRequired", forbidden.MessageKey);
        child.Promote(ChannelMemberRole.Admin);
        Assert.Same(child, channel.RequireAdmin("helper"));
        child.Promote(ChannelMemberRole.Member);
        Assert.Throws<ForbiddenException>(() => channel.RequireAdmin("helper"));
        channel.RemoveMember("helper", "owner");
        Assert.Equal("Chat.ChannelNotFound", Assert.Throws<NotFoundException>(() => channel.RequireMember("helper")).MessageKey);
        Assert.Equal("Chat.ChannelNotFound", Assert.Throws<NotFoundException>(() => channel.RequireAdmin("helper")).MessageKey);
    }

    [Fact]
    public void Pair_membership_is_fixed_and_group_membership_keeps_first_occurrences_and_exact_creator_identity()
    {
        var pair = ChatChannel.CreateDirect("a", "A");
        Assert.Equal(["a", "A"], pair.Members.Select(m => m.UserId));
        Assert.All(pair.Members, m => Assert.Equal(ChannelMemberRole.Member, m.Role));
        Assert.Throws<InvalidOperationException>(() => pair.AddMember("b", "a"));
        Assert.Throws<InvalidOperationException>(() => pair.RemoveMember("A", "a"));

        var group = ChatChannel.CreateGroupDm(["b", "a", "b", "B", "c"], "B");
        Assert.Equal(["b", "a", "B", "c"], group.Members.Select(m => m.UserId));
        Assert.Equal("B", Assert.Single(group.Members, m => m.Role == ChannelMemberRole.Admin).UserId);
        var absent = ChatChannel.CreateGroupDm(["b", "a", "c"], "A");
        Assert.Equal(["b", "a", "c"], absent.Members.Select(m => m.UserId));
        Assert.All(absent.Members, m => Assert.Equal(ChannelMemberRole.Member, m.Role));
    }

    [Theory]
    [InlineData(null, "url")]
    [InlineData("", "url")]
    [InlineData("\u2003\t", "url")]
    [InlineData(null, "contentType")]
    [InlineData("", "contentType")]
    [InlineData("\r\n\u00a0", "contentType")]
    [InlineData(null, "fileName")]
    [InlineData("", "fileName")]
    [InlineData("\u3000", "fileName")]
    public void Attachment_guards_reject_the_first_invalid_field_and_failed_appends_leave_the_owner_unchanged(
        string? invalid, string field)
    {
        var owner = Message.Create(Guid.NewGuid(), "author", "text");
        var existing = owner.AddAttachment(null, "legacy", "text/plain", "kept.txt", 10);
        var events = owner.DomainEvents.ToArray();
        foreach (var asset in new Guid?[] { null, Guid.Empty, Guid.NewGuid() })
        {
            foreach (var poisonLaterFields in new[] { false, true })
            {
                var url = field == "url" ? invalid : "legacy";
                var laterType = poisonLaterFields && field == "url" ? null : "text/plain";
                var laterName = poisonLaterFields ? "" : "file.txt";
                var type = field == "contentType" ? invalid : laterType;
                var name = field == "fileName" ? invalid : laterName;
                RejectText(invalid, field, () => MessageAttachment.Create(owner.Id, asset, url!, type!, name!, 0));
                RejectText(invalid, field, () => owner.AddAttachment(asset, url!, type!, name!, 0));
                Assert.Same(existing, Assert.Single(owner.Attachments));
                Assert.Equal(events, owner.DomainEvents.ToArray());
            }
        }
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(long.MaxValue)]
    public void Attachment_factory_preserves_raw_references_signed_sizes_and_distinct_asset_states(long size)
    {
        var url = " \tغير URI \\?x=1#frag " + new string('z', 2049) + " ";
        var contentType = " Mixed/Type; CHARSET=" + new string('a', 256) + "\n";
        var fileName = " ../目录\\مرفق " + new string('X', 513) + " ";
        var ids = new HashSet<Guid>();
        foreach (var parent in new[] { Guid.Empty, Guid.NewGuid() })
        {
            foreach (var asset in new Guid?[] { null, Guid.Empty, Guid.NewGuid() })
            {
                for (var copy = 0; copy < 2; copy++)
                {
                    var child = MessageAttachment.Create(messageId: parent, fileAssetId: asset,
                        url: url, contentType: contentType, fileName: fileName, sizeBytes: size);
                    Assert.True(ids.Add(child.Id));
                    Assert.Equal(7, child.Id.Version);
                    Assert.Equal(parent, child.MessageId);
                    Assert.Equal(asset, child.FileAssetId);
                    Assert.Equal(url, child.Url);
                    Assert.Equal(contentType, child.ContentType);
                    Assert.Equal(fileName, child.OriginalFileName);
                    Assert.Equal(size, child.SizeBytes);
                    Assert.Empty(child.DomainEvents);
                }
            }
        }
    }

    [Fact]
    public void Owner_appends_distinct_children_even_after_deletion_and_above_the_send_limit()
    {
        var message = Message.Create(Guid.NewGuid(), "author", null);
        var attachments = message.Attachments;
        var ids = new HashSet<Guid>();
        var asset = Guid.NewGuid();
        for (var i = 0; i < 12; i++)
        {
            if (i == 10)
                message.SoftDelete("author", false);

            var events = message.DomainEvents.ToArray();
            var child = message.AddAttachment(asset, " raw ", " TYPE ", " ../file ", -1);
            Assert.Same(child, attachments[i]);
            Assert.Equal(message.Id, child.MessageId);
            Assert.Equal(asset, child.FileAssetId);
            Assert.Equal(" raw ", child.Url);
            Assert.Equal(" TYPE ", child.ContentType);
            Assert.Equal(" ../file ", child.OriginalFileName);
            Assert.Equal(-1, child.SizeBytes);
            Assert.True(ids.Add(child.Id));
            Assert.Empty(child.DomainEvents);
            Assert.Equal(events, message.DomainEvents.ToArray());
        }
    }

    private static void RejectText(string? value, string parameter, Action action)
    {
        if (value is null)
            Assert.Throws<ArgumentNullException>(parameter, action);
        else
            Assert.Throws<ArgumentException>(parameter, action);
    }

    private static void AssertFreshIds(params Guid[] ids)
    {
        Assert.Distinct(ids);
        Assert.All(ids, id => Assert.Equal(7, id.Version));
    }

    [Theory]
    [InlineData(200, 2000, true)]
    [InlineData(201, 2000, false)]
    [InlineData(200, 2001, false)]
    [InlineData(0, 0, false)]
    public async Task Channel_validation_measures_the_submitted_text_before_trimming(int name, int description, bool valid)
    {
        var command = new CreateChannelCommand(name == 0 ? "" : "n".PadRight(name),
            new string(' ', description), false);
        var result = await new CreateChannelCommandValidator().ValidateAsync(command, Token);
        Assert.Equal(valid, result.IsValid);
    }

    [Theory]
    [InlineData(2048, 255, 512, 0, 10, true)]
    [InlineData(2049, 255, 512, 0, 1, false)]
    [InlineData(2048, 256, 512, 0, 1, false)]
    [InlineData(2048, 255, 513, 0, 1, false)]
    [InlineData(2048, 255, 512, -1, 1, false)]
    [InlineData(1, 1, 1, 0, 11, false)]
    [InlineData(1, 1, 1, 0, 0, false)]
    [InlineData(0, 1, 1, 0, 1, false)]
    [InlineData(1, 0, 1, 0, 1, false)]
    [InlineData(1, 1, 0, 0, 1, false)]
    public async Task Send_validation_applies_metadata_limits_even_for_assets(
        int url, int type, int name, long bytes, int count, bool valid)
    {
        var strings = Substitute.For<IStringLocalizer<ChatResources>>();
        strings[Arg.Any<string>()].Returns(call => new LocalizedString(call.Arg<string>(), call.Arg<string>()));
        var validator = new SendMessageCommandValidator(strings);
        foreach (var asset in new Guid?[] { null, Guid.NewGuid() })
        {
            var item = new SendMessageAttachmentInput(asset, new string('u', url), new string('t', type),
                new string('n', name), bytes);
            var command = new SendMessageCommand(Guid.NewGuid(), null, null, Enumerable.Repeat(item, count).ToArray());
            var result = await validator.ValidateAsync(command, Token);
            Assert.Equal(valid, result.IsValid);
        }
    }

    [Fact]
    public async Task Null_command_precedes_identity_and_cancellation_and_dependencies_are_accessed_lazily()
    {
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await canceled.CancelAsync();
        var probe = new SaveProbe();
        await using var db = Context(null, "north", probe);
        var user = User();
        var handler = new CreateChannelCommandHandler(db, user);
        await Assert.ThrowsAsync<ArgumentNullException>("cmd", () => handler.Handle(null!, canceled.Token).AsTask());
        Assert.Empty(user.ReceivedCalls());
        AssertUntouched(db, probe);

        var noDependencies = new CreateChannelCommandHandler(null!, null!);
        await Assert.ThrowsAsync<ArgumentNullException>("cmd", async () => await noDependencies.Handle(null!, Token).ConfigureAwait(true));
        await Assert.ThrowsAsync<NullReferenceException>(async () => await noDependencies.Handle(NewCommand(), Token).ConfigureAwait(true));
        var noDatabase = new CreateChannelCommandHandler(null!, user);
        await Assert.ThrowsAsync<ArgumentException>("name", async () => await noDatabase.Handle(new(" ", null, false), Token).ConfigureAwait(true));
        await Assert.ThrowsAsync<NullReferenceException>(async () => await noDatabase.Handle(NewCommand(), Token).ConfigureAwait(true));
    }

    [Fact]
    public async Task Identity_lookup_failure_precedes_cancellation_and_propagates_the_same_exception()
    {
        var probe = new SaveProbe();
        await using var db = Context(null, "north", probe);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await canceled.CancelAsync();
        var user = Substitute.For<ICurrentUser>();
        var failure = new InvalidOperationException("identity lookup failed");
        user.GetUserId().Returns<Guid>(_ => throw failure);
        var handler = new CreateChannelCommandHandler(db, user);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(new("", null, false), canceled.Token).AsTask());
        Assert.Same(failure, error);
        AssertIdentityOnly(user);
        AssertUntouched(db, probe);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Empty_identity_returns_the_complete_unauthorized_error_before_cancellation_or_name_validation(bool cancel)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        if (cancel)
            await cancellation.CancelAsync();

        var probe = new SaveProbe();
        await using var db = Context(null, "north", probe);
        var user = User(Guid.Empty);
        var handler = new CreateChannelCommandHandler(db, user);
        var error = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            handler.Handle(new("", null, false), cancellation.Token).AsTask());

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal("no current user", error.Message);
        Assert.Equal("Error.NoCurrentUser", error.MessageKey);
        Assert.Null(error.ResourceSource);
        Assert.Empty(error.MessageArgs);
        Assert.Empty(error.ErrorMessages);
        AssertIdentityOnly(user);
        AssertUntouched(db, probe);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \t")]
    [InlineData("valid")]
    public async Task Cancellation_follows_identity_and_precedes_aggregate_creation(string? name)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await cancellation.CancelAsync();
        var probe = new SaveProbe();
        await using var db = Context(null, "north", probe);
        var user = User();
        var handler = new CreateChannelCommandHandler(db, user);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.Handle(new(name!, null, false), cancellation.Token).AsTask());
        Assert.Equal(cancellation.Token, error.CancellationToken);
        AssertIdentityOnly(user);
        AssertUntouched(db, probe);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t \u3000")]
    public async Task Invalid_name_is_rejected_before_any_tracking_or_save(string? name)
    {
        var probe = new SaveProbe();
        await using var db = Context(null, "north", probe);
        var user = User();
        var handler = new CreateChannelCommandHandler(db, user);
        Task Create() => handler.Handle(new(name!, null, true), Token).AsTask();
        if (name is null)
            await Assert.ThrowsAsync<ArgumentNullException>(nameof(name), Create);
        else
            await Assert.ThrowsAsync<ArgumentException>(nameof(name), Create);

        AssertIdentityOnly(user);
        AssertUntouched(db, probe);
    }

    [Fact]
    public async Task Failure_during_tracking_does_not_trigger_save_or_retry()
    {
        var probe = new SaveProbe();
        await using var db = Context(null, "north", probe);
        var failure = new InvalidOperationException("tracking failed");
        int attempts = 0;
        db.ChangeTracker.Tracked += (_, _) =>
        {
            attempts++;
            throw failure;
        };
        var user = User();
        var handler = new CreateChannelCommandHandler(db, user);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(NewCommand(), Token).AsTask());
        Assert.Same(failure, error);
        Assert.Equal(1, attempts);
        AssertIdentityOnly(user);
        Assert.Equal(0, probe.Started);
    }

    private static CreateChannelCommand NewCommand() => new("Research", "Notes", true);

    private static ICurrentUser User(Guid? id = null)
    {
        var user = Substitute.For<ICurrentUser>();
        user.GetUserId().Returns(id ?? Creator);
        return user;
    }

    private static void AssertIdentityOnly(ICurrentUser user)
    {
        user.Received(1).GetUserId();
        Assert.Single(user.ReceivedCalls());
    }

    private static void AssertUntouched(ChatDbContext db, SaveProbe probe)
    {
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Equal(0, probe.Started);
    }

    private static ChatDbContext Context(SqliteConnection? connection, string? tenant = "north", params IInterceptor[] interceptors)
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var info = tenant is null ? null : new AppTenantInfo(tenant, tenant) { ConnectionString = string.Empty };
        var context = new MultiTenantContext<AppTenantInfo>(info);
        accessor.MultiTenantContext.Returns(context);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(context);

        var options = new DbContextOptionsBuilder<ChatDbContext>();
        if (connection is null)
            options.UseNpgsql();
        else
            options.UseSqlite(connection);

        options.AddInterceptors(interceptors);
        return new ChatDbContext(accessor, options.Options, Options.Create(new DatabaseOptions()),
            Substitute.For<IHostEnvironment>());
    }

    private sealed class SaveProbe : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;
        public int Started { get; private set; }
        public int Completed { get; private set; }
        public CancellationToken ObservedToken { get; private set; }
        public Func<ChatDbContext, CancellationToken, Task>? BeforeWrite { get; init; }
        public Func<int, CancellationToken, int>? AfterWrite { get; init; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => throw new InvalidOperationException("The handler must use asynchronous persistence.");

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Started++;
            ObservedToken = cancellationToken;
            _entered.TrySetResult();
            if (BeforeWrite is not null)
                await BeforeWrite(Assert.IsType<ChatDbContext>(eventData.Context), cancellationToken).ConfigureAwait(false);
            return result;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            Completed++;
            return ValueTask.FromResult(AfterWrite?.Invoke(result, cancellationToken) ?? result);
        }
    }

    private static SqliteConnection NewDatabase() => new("Data Source=:memory:");

    private static SqliteConnection NewDatabase(SqliteConnectionStringBuilder settings) => new(settings.ToString());

    private static async Task InitializeAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var schema = Context(connection);
        await using (schema.ConfigureAwait(false))
        {
            await schema.Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    [Theory]
    [InlineData("  Field / TEAM 42! ", "Field / TEAM 42!", "field-team-42", "  Notes \t", "Notes", true)]
    [InlineData("\t...!? ", "...!?", "", null, null, false)]
    [InlineData("  Équipe ٣_فريق  ", "Équipe ٣_فريق", "équipe-٣-فريق", "\u3000 ", "", true)]
    public async Task Create_persists_the_normalized_channel_with_exactly_one_creator_and_one_pending_event(
        string rawName, string name, string slug, string? rawDescription, string? description, bool isPrivate)
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var start = DateTime.UtcNow;
        Guid eventChannel = Guid.Empty;
        var probe = new SaveProbe
        {
            BeforeWrite = (context, _) =>
            {
                var channel = Assert.Single(context.ChangeTracker.Entries<ChatChannel>());
                var member = Assert.Single(context.ChangeTracker.Entries<ChannelMember>());
                Assert.Equal(EntityState.Added, channel.State);
                Assert.Equal(EntityState.Added, member.State);
                Assert.Same(Assert.Single(channel.Entity.Members), member.Entity);
                Assert.Empty(member.Entity.DomainEvents);
                var created = Assert.IsType<ChannelCreatedDomainEvent>(Assert.Single(channel.Entity.DomainEvents));
                eventChannel = created.ChannelId;
                Assert.Equal(channel.Entity.Id, eventChannel);
                Assert.Equal(ChannelType.Channel, created.Type);
                Assert.Equal(name, created.Name);
                Assert.Equal(Creator.ToString("D"), created.CreatedByUserId);
                Assert.Equal(TimeSpan.Zero, created.OccurredOnUtc.Offset);
                Assert.InRange(created.OccurredOnUtc.UtcDateTime, start, DateTime.UtcNow);
                AssertFreshIds(channel.Entity.Id, member.Entity.Id, created.EventId);
                Assert.Equal(DateTimeKind.Utc, channel.Entity.CreatedAtUtc.Kind);
                Assert.Equal(DateTimeKind.Utc, member.Entity.JoinedAtUtc.Kind);
                Assert.InRange(channel.Entity.CreatedAtUtc, start, DateTime.UtcNow);
                Assert.InRange(member.Entity.JoinedAtUtc, start, DateTime.UtcNow);
                return Task.CompletedTask;
            }
        };

        var user = User();
        var reads = new ReadProbe();
        await using var db = Context(connection, "north", probe, reads);
        var handler = new CreateChannelCommandHandler(db, user);
        var id = await handler.Handle(new(rawName, rawDescription, isPrivate), request.Token);

        AssertIdentityOnly(user);
        Assert.Equal(1, probe.Started);
        Assert.Equal(1, probe.Completed);
        Assert.Equal(request.Token, probe.ObservedToken);
        Assert.Equal(0, reads.Queries);
        Assert.Equal(eventChannel, id);
        await using var reader = Context(connection);
        var persisted = Assert.Single(await reader.Channels.ToListAsync(Token));
        Assert.Equal(id, persisted.Id);
        Assert.Equal(ChannelType.Channel, persisted.Type);
        Assert.Equal(2, (int)persisted.Type);
        Assert.Equal(name, persisted.Name);
        Assert.Equal(slug, persisted.Slug);
        Assert.Equal(description, persisted.Description);
        Assert.Equal(isPrivate, persisted.IsPrivate);
        Assert.Equal(Creator.ToString("D"), persisted.CreatedByUserId);
        Assert.Null(persisted.DirectKey);
        Assert.Null(persisted.UpdatedAtUtc);
        Assert.Null(persisted.LastMessageAtUtc);
        Assert.False(persisted.IsDeleted);
        Assert.Null(persisted.DeletedOnUtc);
        Assert.Null(persisted.DeletedBy);
        Assert.Empty(await reader.Messages.ToListAsync(Token));
        var admin = Assert.Single(persisted.Members);
        Assert.Equal(id, admin.ChannelId);
        Assert.Equal(Creator.ToString("D"), admin.UserId);
        Assert.Equal(ChannelMemberRole.Admin, admin.Role);
        Assert.Null(admin.LastReadMessageId);
        Assert.All(reader.ChangeTracker.Entries(), row => Assert.Equal("north", row.Property("TenantId").CurrentValue));
    }

    private sealed class ReadProbe : DbCommandInterceptor
    {
        public int Queries { get; private set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            if (eventData.CommandSource != CommandSource.SaveChanges)
                Queries++;
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default) => ValueTask.FromResult(ReaderExecuting(command, eventData, result));
    }

    [Fact]
    public async Task Overlong_input_reaches_the_save_and_success_waits_for_completion_even_if_zero_rows_are_reported()
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var command = new CreateChannelCommand(new string('n', 201), new string('d', 2001), false);
        var probe = new SaveProbe
        {
            BeforeWrite = (_, token) => release.Task.WaitAsync(token),
            // SQLite performs the actual write. Change only the completion count seen by the handler.
            AfterWrite = (rows, _) =>
            {
                Assert.Equal(2, rows);
                return 0;
            }
        };
        await using var db = Context(connection, "north", probe);
        var handler = new CreateChannelCommandHandler(db, User());
        var pending = handler.Handle(command, Token).AsTask();
        try
        {
            await probe.Entered.WaitAsync(TimeSpan.FromSeconds(10), Token);
            Assert.False(pending.IsCompleted);
            Assert.Equal(0, probe.Completed);
        }
        finally
        {
            release.TrySetResult();
        }

        var id = await pending.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.Equal(1, probe.Completed);
        await using var reader = Context(connection);
        var channel = await reader.Channels.SingleAsync(Token);
        Assert.Equal(id, channel.Id);
        Assert.Equal(command.Name, channel.Name);
        Assert.Equal(command.Description, channel.Description);
    }

    [Fact]
    public async Task Failure_before_the_write_leaves_only_tracked_changes_and_propagates_the_original_error()
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        var failure = new InvalidOperationException("write failed");
        var probe = new SaveProbe { BeforeWrite = (_, _) => Task.FromException(failure) };
        await using var writer = Context(connection, "north", probe);
        var handler = new CreateChannelCommandHandler(writer, User());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(NewCommand(), Token).AsTask());

        Assert.Same(failure, error);
        Assert.Equal(1, probe.Started);
        Assert.Equal(0, probe.Completed);
        Assert.Equal(EntityState.Added, Assert.Single(writer.ChangeTracker.Entries<ChatChannel>()).State);
        Assert.Equal(EntityState.Added, Assert.Single(writer.ChangeTracker.Entries<ChannelMember>()).State);
        await using var reader = Context(connection);
        Assert.Empty(await reader.Channels.ToListAsync(Token));
        Assert.Empty(await reader.Set<ChannelMember>().ToListAsync(Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_during_save_is_propagated_and_durability_depends_on_the_commit_boundary(bool afterCommit)
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var error = new OperationCanceledException(request.Token);
        var probe = new SaveProbe
        {
            BeforeWrite = async (_, _) =>
            {
                if (afterCommit)
                    return;
                await request.CancelAsync().ConfigureAwait(true);
                throw error;
            },
            AfterWrite = (_, _) =>
            {
                request.Cancel();
                throw error;
            }
        };

        await using var db = Context(connection, "north", probe);
        var handler = new CreateChannelCommandHandler(db, User());
        var observed = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.Handle(NewCommand(), request.Token).AsTask());
        Assert.Same(error, observed);
        Assert.Equal(request.Token, probe.ObservedToken);
        Assert.True(request.IsCancellationRequested);
        Assert.Equal(1, probe.Started);
        Assert.Equal(afterCommit ? 1 : 0, probe.Completed);
        await using var reader = Context(connection);
        Assert.Equal(afterCommit ? 1 : 0, await reader.Channels.CountAsync(Token));
        Assert.Equal(afterCommit ? 1 : 0, await reader.Set<ChannelMember>().CountAsync(Token));
    }

    [Fact]
    public void PostgreSql_model_preserves_scoped_keys_optional_references_lengths_and_cascades()
    {
        using var db = Context(null);
        var channel = Entity<ChatChannel>(db, "Channels");
        var member = Entity<ChannelMember>(db, "ChannelMembers");
        var message = Entity<Message>(db, "Messages");
        var attachment = Entity<MessageAttachment>(db, "MessageAttachments");

        AssertField(channel, "CreatedByUserId", typeof(string), false, 64);
        AssertField(channel, "Name", typeof(string), true, 200);
        AssertField(channel, "Slug", typeof(string), true, 220);
        AssertField(channel, "Description", typeof(string), true, 2000);
        var slug = Assert.Single(channel.GetIndexes(), i => i.GetDatabaseName() == "IX_Channels_Slug");
        Assert.True(slug.IsUnique);
        Assert.Equal(["Slug", "TenantId"], slug.Properties.Select(p => p.Name));
        Assert.Contains("Slug", slug.GetFilter(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsDeleted", slug.GetFilter(), StringComparison.OrdinalIgnoreCase);
        Assert.True(channel.FindNavigation("Members")!.IsEagerLoaded);

        AssertField(member, "UserId", typeof(string), false, 64);
        AssertField(member, "ChannelId", typeof(Guid), false);
        AssertField(member, "Role", typeof(ChannelMemberRole), false);
        AssertField(member, "JoinedAtUtc", typeof(DateTime), false);
        AssertField(member, "LastReadMessageId", typeof(Guid?), true);
        var membership = Assert.Single(member.GetIndexes(), i => i.GetDatabaseName() == "IX_ChannelMembers_UserId_ChannelId");
        Assert.True(membership.IsUnique);
        Assert.Equal(["UserId", "ChannelId", "TenantId"], membership.Properties.Select(p => p.Name));
        AssertCascade(member, channel, "ChannelId");
        AssertCascade(message, channel, "ChannelId");
        AssertCascade(attachment, message, "MessageId");
        Assert.Empty(member.FindProperty("LastReadMessageId")!.GetContainingForeignKeys());

        AssertField(attachment, "MessageId", typeof(Guid), false);
        AssertField(attachment, "FileAssetId", typeof(Guid?), true);
        AssertField(attachment, "Url", typeof(string), false, 2048);
        AssertField(attachment, "ContentType", typeof(string), false, 255);
        AssertField(attachment, "OriginalFileName", typeof(string), false, 512);
        AssertField(attachment, "SizeBytes", typeof(long), false);
        Assert.Empty(attachment.FindProperty("FileAssetId")!.GetContainingForeignKeys());
        Assert.Contains(attachment.GetIndexes(), i => i.Properties[0].Name == "MessageId");
        foreach (var navigation in new[] { "Attachments", "Mentions", "Reactions" })
            Assert.True(message.FindNavigation(navigation)!.IsEagerLoaded);
    }

    private static IEntityType Entity<T>(ChatDbContext db, string table)
    {
        var entity = db.Model.FindEntityType(typeof(T));
        Assert.NotNull(entity);
        Assert.Equal("chat", entity.GetSchema());
        Assert.Equal(table, entity.GetTableName());
        var key = Assert.Single(entity.FindPrimaryKey()!.Properties);
        Assert.Equal("Id", key.Name);
        Assert.Equal(typeof(Guid), key.ClrType);
        AssertField(entity, "TenantId", typeof(string), false);
        Assert.True(entity.FindProperty("TenantId")!.IsShadowProperty());
        return entity;
    }

    private static void AssertField(IEntityType entity, string name, Type type, bool nullable, int? max = null)
    {
        var field = entity.FindProperty(name);
        Assert.NotNull(field);
        Assert.Equal(type, field.ClrType);
        Assert.Equal(nullable, field.IsNullable);
        if (max.HasValue)
            Assert.Equal(max, field.GetMaxLength());
    }

    private static void AssertCascade(IEntityType dependent, IEntityType principal, string name)
    {
        var foreignKey = Assert.Single(dependent.GetForeignKeys(), fk =>
            fk.PrincipalEntityType == principal && fk.Properties.Any(p => p.Name == name));
        Assert.True(foreignKey.IsRequired);
        Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
    }

    [Theory]
    [InlineData("Design / REVIEW", " design review ")]
    [InlineData("***", "...")]
    public async Task Live_slug_uniqueness_is_atomic_scoped_to_the_tenant_and_released_by_archive(string first, string duplicate)
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        var user = User();
        await using var original = Context(connection);
        var originalId = await new CreateChannelCommandHandler(original, user).Handle(new(first, null, true), Token);

        var probe = new SaveProbe();
        await using var conflict = Context(connection, "north", probe);
        var rejected = new CreateChannelCommandHandler(conflict, user);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() =>
            rejected.Handle(new(duplicate, null, false), Token).AsTask());
        Assert.Equal(19, Assert.IsType<SqliteException>(error.InnerException).SqliteErrorCode);
        Assert.Equal(1, probe.Started);
        Assert.Equal(0, probe.Completed);
        var rejectedId = Assert.Single(conflict.ChangeTracker.Entries<ChatChannel>()).Entity.Id;

        await using var south = Context(connection, "south");
        Assert.Empty(await south.Channels.ToListAsync(Token));
        Assert.Empty(await south.Set<ChannelMember>().ToListAsync(Token));
        var otherId = await new CreateChannelCommandHandler(south, user).Handle(new(first, null, true), Token);

        await using var archive = Context(connection);
        var existing = await archive.Channels.SingleAsync(Token);
        Assert.Equal(originalId, existing.Id);
        Assert.Equal(originalId, (await archive.Set<ChannelMember>().SingleAsync(Token)).ChannelId);
        existing.Archive(Creator.ToString("D"));
        await archive.SaveChangesAsync(Token);

        await using var replacement = Context(connection);
        Assert.Empty(await replacement.Channels.ToListAsync(Token));
        var replacementId = await new CreateChannelCommandHandler(replacement, user).Handle(new(first, null, true), Token);
        AssertFreshIds(originalId, rejectedId, otherId, replacementId);
        await using var northReader = Context(connection);
        await using var southReader = Context(connection, "south");
        Assert.Equal(replacementId, (await northReader.Channels.SingleAsync(Token)).Id);
        Assert.Equal(otherId, (await southReader.Channels.SingleAsync(Token)).Id);
    }

    [Fact]
    public async Task Independent_scopes_round_trip_role_marker_and_attachment_changes_and_isolate_each_child_set()
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        await using var writer = Context(connection);
        var channel = ChatChannel.CreateChannel("Workspace", null, true, "ana");
        var subject = channel.AddMember("Ana", "ana");
        var message = Message.Create(channel.Id, "ana", "file");
        var file = Guid.NewGuid();
        var attachment = message.AddAttachment(file, " legacy ref ", " Mixed/Type ", " ملف.json ", long.MinValue);
        message.AddAttachment(null, "second", "text/plain", "second.txt", long.MaxValue);
        writer.Channels.Add(channel);
        writer.Messages.Add(message);
        await writer.SaveChangesAsync(Token);

        await using var update = Context(connection);
        var member = Assert.Single((await update.Channels.SingleAsync(Token)).Members, m => m.Id == subject.Id);
        var marker = Guid.NewGuid();
        member.Promote(ChannelMemberRole.Admin);
        member.MarkRead(marker);
        await update.SaveChangesAsync(Token);

        await using var reader = Context(connection);
        var loaded = await reader.Channels.SingleAsync(Token);
        var persisted = Assert.Single(loaded.Members, m => m.UserId == "Ana");
        Assert.Equal(subject.Id, persisted.Id);
        Assert.Equal(ChannelMemberRole.Admin, persisted.Role);
        Assert.Equal(marker, persisted.LastReadMessageId);
        Assert.Null(Assert.Single(loaded.Members, m => m.UserId == "ana").LastReadMessageId);
        var parent = await reader.Messages.SingleAsync(Token);
        var stored = Assert.Single(parent.Attachments, a => a.Id == attachment.Id);
        Assert.Equal(message.Id, stored.MessageId);
        Assert.Equal(file, stored.FileAssetId);
        Assert.Equal(" legacy ref ", stored.Url);
        Assert.Equal(" Mixed/Type ", stored.ContentType);
        Assert.Equal(" ملف.json ", stored.OriginalFileName);
        Assert.Equal(long.MinValue, stored.SizeBytes);
        Assert.Equal(long.MaxValue, Assert.Single(parent.Attachments, a => a.FileAssetId is null).SizeBytes);
        Assert.All(reader.ChangeTracker.Entries(), row => Assert.Equal("north", row.Property("TenantId").CurrentValue));

        await using var other = Context(connection, "south");
        Assert.Empty(await other.Channels.ToListAsync(Token));
        Assert.Empty(await other.Set<ChannelMember>().ToListAsync(Token));
        Assert.Empty(await other.Messages.ToListAsync(Token));
        Assert.Empty(await other.Set<MessageAttachment>().ToListAsync(Token));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("north", true)]
    public async Task Missing_tenant_or_a_conflicting_member_tenant_prevents_the_whole_graph_from_being_written(
        string? tenant, bool conflict)
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        await using var writer = Context(connection, tenant);
        var channel = ChatChannel.CreateChannel("Crosscheck", null, false, "ana");
        writer.Channels.Add(channel);
        if (conflict)
            writer.Entry(Assert.Single(channel.Members)).Property("TenantId").CurrentValue = "south";

        await Assert.ThrowsAsync<MultiTenantException>(() => writer.SaveChangesAsync(Token));
        foreach (var scope in new[] { "north", "south" })
        {
            await using var reader = Context(connection, scope);
            Assert.Empty(await reader.Channels.ToListAsync(Token));
            Assert.Empty(await reader.Set<ChannelMember>().ToListAsync(Token));
        }
    }

    [Fact]
    public async Task Two_overlapping_creates_reach_save_with_distinct_graphs_and_only_one_graph_commits()
    {
        var settings = new SqliteConnectionStringBuilder
        {
            DataSource = Guid.NewGuid().ToString("N"),
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false,
            DefaultTimeout = 5
        };
        await using var firstConnection = NewDatabase(settings);
        await using var secondConnection = NewDatabase(settings);
        await InitializeAsync(firstConnection, Token);
        await secondConnection.OpenAsync(Token);

        var firstGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstProbe = new SaveProbe { BeforeWrite = (_, token) => firstGate.Task.WaitAsync(token) };
        var secondProbe = new SaveProbe { BeforeWrite = (_, token) => secondGate.Task.WaitAsync(token) };
        await using var first = Context(firstConnection, "north", firstProbe);
        await using var second = Context(secondConnection, "north", secondProbe);
        var command = NewCommand();
        var winner = new CreateChannelCommandHandler(first, User()).Handle(command, Token).AsTask();
        var loser = new CreateChannelCommandHandler(second, User()).Handle(command, Token).AsTask();

        // Hold both before SQL and order the commits explicitly to avoid a timing-dependent SQLite lock race.
        Guid id;
        try
        {
            await Task.WhenAll(firstProbe.Entered, secondProbe.Entered).WaitAsync(TimeSpan.FromSeconds(10), Token);
            Assert.Equal(1, firstProbe.Started);
            Assert.Equal(1, secondProbe.Started);
            Assert.False(winner.IsCompleted);
            Assert.False(loser.IsCompleted);
            firstGate.SetResult();
            id = await winner.WaitAsync(TimeSpan.FromSeconds(10), Token);
        }
        finally
        {
            firstGate.TrySetResult();
            secondGate.TrySetResult();
        }

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => loser.WaitAsync(TimeSpan.FromSeconds(10), Token));
        Assert.Equal(19, Assert.IsType<SqliteException>(error.InnerException).SqliteErrorCode);
        Assert.Equal(1, secondProbe.Started);
        Assert.Equal(0, secondProbe.Completed);
        var rejected = Assert.Single(second.ChangeTracker.Entries<ChatChannel>()).Entity;
        Assert.NotEqual(id, rejected.Id);
        await using var reader = Context(firstConnection);
        Assert.Equal(id, (await reader.Channels.SingleAsync(Token)).Id);
        Assert.Equal(id, (await reader.Set<ChannelMember>().SingleAsync(Token)).ChannelId);
    }

    [Fact]
    public async Task Save_includes_pending_work_and_the_store_rejects_duplicate_members_and_cascades_physical_deletes()
    {
        await using var connection = NewDatabase();
        await InitializeAsync(connection, Token);
        var probe = new SaveProbe();
        await using var db = Context(connection, "north", probe);
        var previous = ChatChannel.CreateChannel("Previous", null, false, "user");
        var message = Message.Create(previous.Id, "user", "note");
        message.AddAttachment(null, "raw", "text/plain", "note.txt", 3);
        db.Channels.Add(previous);
        db.Messages.Add(message);
        var created = await new CreateChannelCommandHandler(db, User()).Handle(NewCommand(), Token);
        Assert.Equal(1, probe.Started);
        Assert.Equal(1, probe.Completed);

        await using var duplicate = Context(connection);
        duplicate.Set<ChannelMember>().Add(ChannelMember.Create(previous.Id, "user", ChannelMemberRole.Member));
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => duplicate.SaveChangesAsync(Token));
        Assert.Equal(19, Assert.IsType<SqliteException>(error.InnerException).SqliteErrorCode);

        await using var remove = Context(connection);
        Assert.Equal(2, await remove.Channels.CountAsync(Token));
        Assert.Equal(2, await remove.Set<ChannelMember>().CountAsync(Token));
        Assert.Equal(1, await remove.Messages.CountAsync(Token));
        Assert.Equal(1, await remove.Set<MessageAttachment>().CountAsync(Token));
        Assert.Equal(1, await remove.Channels.Where(c => c.Id == previous.Id).ExecuteDeleteAsync(Token));

        await using var reader = Context(connection);
        Assert.Equal(created, (await reader.Channels.SingleAsync(Token)).Id);
        Assert.Equal(created, (await reader.Set<ChannelMember>().SingleAsync(Token)).ChannelId);
        Assert.Empty(await reader.Messages.ToListAsync(Token));
        Assert.Empty(await reader.Set<MessageAttachment>().ToListAsync(Token));
    }
}
