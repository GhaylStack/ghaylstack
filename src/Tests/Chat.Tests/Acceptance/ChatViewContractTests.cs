using System.Collections.ObjectModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Channels.DiscoverChannels;
using GhaylStack.Modules.Chat.Features.v1.Channels.GetChannelById;
using GhaylStack.Modules.Chat.Features.v1.Channels.ListMyChannels;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Chat.Features.v1.Messages.GetPinnedMessages;
using GhaylStack.Modules.Chat.Features.v1.Messages.ListChannelMessages;
using GhaylStack.Modules.Chat.Features.v1.Messages.ListMessageReplies;
using GhaylStack.Modules.Chat.Features.v1.Search;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace Chat.Tests.Acceptance;

public sealed class ChatViewContractTests
{
    private static readonly Guid ChannelId = Guid.Parse("10101010-1111-4111-8111-000000000001");
    private static readonly Guid ParentId = Guid.Parse("20202020-2222-4222-8222-000000000002");
    private const string Author = "author";
    private const string Creator = "founder";
    private const string Reader = "reader";

    [Fact]
    public void Mapper_is_internal_with_five_public_static_extension_overloads()
    {
        var container = typeof(ChatMappers);
        Assert.True(container.IsNotPublic && container.IsAbstract && container.IsSealed);
        var methods = container.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        CheckExtension<ChannelMember, ChannelMemberDto>("m");
        CheckExtension<ChatChannel, ChannelDto>("c");
        CheckExtension<MessageAttachment, MessageAttachmentDto>("a");
        CheckExtension<MessageReaction, MessageReactionDto>("r");
        CheckExtension<Message, MessageDto>("m");
        Assert.Equal(5, methods.Length);

        void CheckExtension<TSource, TResult>(string receiver)
        {
            var method = Assert.Single(methods, m => m.ReturnType == typeof(TResult));
            Assert.Equal("ToDto", method.Name);
            Assert.True(method.IsDefined(typeof(ExtensionAttribute)));
            var args = method.GetParameters();
            Assert.Equal(typeof(TSource), args[0].ParameterType);
            Assert.Equal(receiver, args[0].Name);
            Assert.False(args[0].IsOptional);
            if (typeof(TSource) == typeof(ChatChannel))
            {
                var unread = Assert.Single(args.Skip(1));
                Assert.Equal("unreadCount", unread.Name);
                Assert.Equal(typeof(int), unread.ParameterType);
                Assert.True(unread.IsOptional);
                Assert.Equal(0, unread.DefaultValue);
            }
            else
            {
                Assert.Single(args);
            }
        }
    }

    [Fact]
    public void Public_records_expose_only_the_declared_values()
    {
        PublicShape<ChannelMemberDto>("Id UserId Role JoinedAtUtc LastReadMessageId");
        PublicShape<ChannelDto>("Id Type Name Slug Description IsPrivate CreatedByUserId CreatedAtUtc " +
            "UpdatedAtUtc LastMessageAtUtc UnreadCount Members");
        PublicShape<MessageAttachmentDto>("Id FileAssetId Url ContentType OriginalFileName SizeBytes");
        PublicShape<MessageReactionDto>("Id MessageId UserId Emoji CreatedAtUtc");
        PublicShape<MessageDto>("Id ChannelId AuthorUserId Body ParentMessageId ReplyCount EditedAtUtc " +
            "DeletedAtUtc CreatedAtUtc Attachments Reactions IsPinned PinnedByUserId PinnedAtUtc");

        var message = new MessageDto(ParentId, ChannelId, Author, null, null, 0, null, null, default, [], []);
        Assert.False(message.IsPinned);
        Assert.Null(message.PinnedByUserId);
        Assert.Null(message.PinnedAtUtc);

        static void PublicShape<T>(string names)
        {
            Assert.True(typeof(T).IsPublic && typeof(T).IsSealed);
            var properties = typeof(T).GetProperties(BindingFlags.Instance | BindingFlags.Public);
            var expected = names.Split(' ');
            Assert.Equal(expected.Order(StringComparer.Ordinal), properties.Select(p => p.Name).Order(StringComparer.Ordinal));
            Assert.Empty(typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance));
            var constructor = Assert.Single(typeof(T).GetConstructors());
            Assert.Equal(expected, constructor.GetParameters().Select(p => p.Name));
        }
    }

    [Fact]
    public void All_null_receivers_throw_synchronously()
    {
        Assert.Throws<NullReferenceException>(() => ChatMappers.ToDto((ChannelMember)null!));
        Assert.Throws<NullReferenceException>(() => ChatMappers.ToDto((ChatChannel)null!));
        Assert.Throws<NullReferenceException>(() => ChatMappers.ToDto((MessageAttachment)null!));
        Assert.Throws<NullReferenceException>(() => ChatMappers.ToDto((MessageReaction)null!));
        Assert.Throws<NullReferenceException>(() => ChatMappers.ToDto((Message)null!));
    }

    [Fact]
    public void Member_view_preserves_unknown_roles_exact_subject_and_independent_read_markers()
    {
        var member = ChannelMember.Create(ChannelId, "  علي / AlI  ", (ChannelMemberRole)77);
        var before = member.ToDto();
        Assert.Equal(new ChannelMemberDto(member.Id, "  علي / AlI  ", (ChannelMemberRole)77, member.JoinedAtUtc, null), before);
        Assert.Equal(DateTimeKind.Utc, before.JoinedAtUtc.Kind);

        member.MarkRead(Guid.Empty);
        var emptyMarker = member.ToDto();
        member.Promote(ChannelMemberRole.Admin);
        member.MarkRead(ParentId);
        var after = member.ToDto();
        Assert.NotSame(after, member.ToDto());
        Assert.Null(before.LastReadMessageId);
        Assert.Equal(before with { LastReadMessageId = Guid.Empty }, emptyMarker);
        Assert.Equal(before with { LastReadMessageId = ParentId, Role = ChannelMemberRole.Admin }, after);
        Assert.Empty(member.DomainEvents);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-4)]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(int.MaxValue)]
    public void Loaded_members_and_unread_total_are_independent_even_after_archiving(int count)
    {
        var channel = ChatChannel.CreateChannel("Field", null, false, Creator);
        var guest = channel.AddMember("zeta", Creator);
        channel.AddMember("alpha", Creator);
        channel.MarkRead("alpha", ParentId);
        var original = ChannelSnapshot(channel);
        Assert.Equal(0, original.UnreadCount);
        Assert.Null(original.LastMessageAtUtc);
        Assert.Null(original.Description);
        Assert.False(original.IsPrivate);

        guest.Promote(ChannelMemberRole.Admin);
        channel.MarkRead("zeta", Guid.Empty);
        channel.MarkRead("alpha", ChannelId);
        channel.Rename("نقاش / Team", "  تفاصيل  ");
        channel.SetPrivate(true);
        channel.TouchLastMessage(new DateTime(638555555555555557, DateTimeKind.Utc));
        channel.RemoveMember("alpha", Creator);
        channel.AddMember(Reader, Creator);
        channel.Archive(Creator);

        var archived = ChannelSnapshot(channel, count);
        Assert.True(archived.IsPrivate);
        Assert.Equal(new[] { Creator, "zeta", Reader }, archived.Members.Select(m => m.UserId));
        Assert.Equal(Guid.Empty, archived.Members[1].LastReadMessageId);
        Assert.Equal(ChannelMemberRole.Admin, archived.Members[1].Role);
        Assert.Equal(new[] { Creator, "zeta", "alpha" }, original.Members.Select(m => m.UserId));
        Assert.Equal(ChannelMemberRole.Member, original.Members[1].Role);
        Assert.Null(original.Members[1].LastReadMessageId);
        Assert.Equal(ParentId, original.Members[2].LastReadMessageId);
        Assert.Equal("Field", original.Name);
    }

    [Fact]
    public void Direct_group_and_empty_channel_memberships_are_frozen_in_loaded_order()
    {
        var direct = ChatChannel.CreateDirect("B", "a");
        var pair = ChannelSnapshot(direct);
        Assert.Equal(ChannelType.DirectMessage, pair.Type);
        Assert.Null(pair.Name);
        Assert.Null(pair.Description);
        Assert.Null(pair.Slug);

        var group = ChatChannel.CreateGroupDm(["zeta", Creator, "Zeta", Reader], Creator);
        var first = ChannelSnapshot(group);
        var second = ChannelSnapshot(group);
        Assert.Equal(ChannelType.GroupMessage, first.Type);
        Assert.NotSame(first.Members, second.Members);
        Assert.NotSame(first.Members[0], second.Members[0]);
        var members = Assert.IsType<ChannelMemberDto[]>(first.Members);
        members[0] = members[1];
        Assert.Equal("zeta", second.Members[0].UserId);
        Assert.Equal("zeta", group.Members[0].UserId);

        var channel = ChatChannel.CreateChannel("Empty", "", true, Creator);
        channel.RemoveMember(Creator, Creator);
        Assert.Empty(ChannelSnapshot(channel).Members);
    }

    [Theory]
    [InlineData(null, long.MinValue)]
    [InlineData("00000000-0000-0000-0000-000000000000", 0L)]
    [InlineData("30303030-3333-4333-8333-000000000003", long.MaxValue)]
    public void Attachment_view_keeps_raw_reference_and_signed_size(string? fileId, long size)
    {
        Guid? asset = fileId is null ? null : Guid.Parse(fileId);
        var attachment = MessageAttachment.Create(ParentId, asset, "  /Files/%2f?ref=٣  ", " Text/PLAIN ", "  أصل.TXT ", size);
        var dto = attachment.ToDto();
        Assert.Equal(new MessageAttachmentDto(attachment.Id, asset, "  /Files/%2f?ref=٣  ", " Text/PLAIN ", "  أصل.TXT ", size), dto);
        Assert.NotSame(dto, attachment.ToDto());
        Assert.Equal(ParentId, attachment.MessageId);
        Assert.Empty(attachment.DomainEvents);
    }

    [Fact]
    public void Reaction_view_keeps_both_ids_subject_and_exact_emoji()
    {
        var reaction = MessageReaction.Create(ParentId, "مشارك", "  👩🏽‍💻  ");
        var dto = reaction.ToDto();
        Assert.Equal(new MessageReactionDto(reaction.Id, ParentId, "مشارك", "  👩🏽‍💻  ", reaction.CreatedAtUtc), dto);
        Assert.Equal(DateTimeKind.Utc, dto.CreatedAtUtc.Kind);
        Assert.NotSame(dto, reaction.ToDto());
        Assert.Empty(reaction.DomainEvents);
    }

    [Fact]
    public void Edited_pinned_tombstone_keeps_children_parent_and_reply_metadata()
    {
        var message = Message.Create(ChannelId, Author, "@reader بداية", ParentId,
            [new Message.ParsedMention(Reader, 0, 7)]);
        var reply = MessageSnapshot(message);
        Assert.Equal(ParentId, reply.ParentMessageId);
        Assert.Equal("@reader بداية", reply.Body);
        Assert.False(reply.IsPinned);
        Assert.Null(reply.EditedAtUtc);
        Assert.Null(reply.DeletedAtUtc);
        Assert.Empty(reply.Attachments);
        Assert.Empty(reply.Reactions);

        message.IncrementReplyCount();
        message.IncrementReplyCount();
        message.AddAttachment(ChannelId, "/stored", "text/plain", "أ.txt", 15);
        message.AddAttachment(ChannelId, "/stored", "text/plain", "أ.txt", 15);
        message.AddAttachment(null, "https://legacy.invalid/z", "image/png", "Z.png", 42);
        message.AddReaction("zeta", "👍");
        message.AddReaction("alpha", "👍");
        message.AddReaction("zeta", "😃");
        message.Edit("تعديل", Author);
        message.Pin("moderator");
        var pinned = MessageSnapshot(message);
        Assert.Equal(2, pinned.ReplyCount);
        Assert.True(pinned.IsPinned);
        Assert.Equal("moderator", pinned.PinnedByUserId);
        Assert.NotNull(pinned.PinnedAtUtc);
        Assert.NotNull(pinned.EditedAtUtc);
        Assert.Equal("تعديل", pinned.Body);
        Assert.NotEqual(pinned.Attachments[0].Id, pinned.Attachments[1].Id);
        Assert.Equal(new[] { "zeta", "alpha", "zeta" }, pinned.Reactions.Select(r => r.UserId));

        message.Unpin("moderator");
        message.DecrementReplyCount();
        Assert.True(message.RemoveReaction("zeta", "👍"));
        var unpinned = MessageSnapshot(message);
        Assert.False(unpinned.IsPinned);
        Assert.Null(unpinned.PinnedAtUtc);
        Assert.Null(unpinned.PinnedByUserId);
        Assert.Equal(2, unpinned.Reactions.Count);
        Assert.Equal(1, unpinned.ReplyCount);

        message.Pin("second");
        message.SoftDelete(Author, isModerator: false);
        var tombstone = MessageSnapshot(message);
        Assert.Null(tombstone.Body);
        Assert.NotNull(tombstone.DeletedAtUtc);
        Assert.Equal(Author, tombstone.AuthorUserId);
        Assert.Equal(pinned.EditedAtUtc, tombstone.EditedAtUtc);
        Assert.Equal(1, tombstone.ReplyCount);
        Assert.Equal(ParentId, tombstone.ParentMessageId);
        Assert.True(tombstone.IsPinned);
        Assert.Equal("second", tombstone.PinnedByUserId);
        Assert.Equal(pinned.Attachments.ToArray(), tombstone.Attachments.ToArray());
        Assert.Equal(unpinned.Reactions.ToArray(), tombstone.Reactions.ToArray());

        Assert.Null(pinned.DeletedAtUtc);
        Assert.Equal("تعديل", pinned.Body);
        Assert.Equal(3, pinned.Reactions.Count);
        Assert.Equal("moderator", pinned.PinnedByUserId);
        Assert.Empty(reply.Attachments);
        Assert.Empty(reply.Reactions);
    }

    [Fact]
    public void Live_attachment_only_message_has_independent_child_arrays_and_no_deletion_time()
    {
        var message = Message.Create(ChannelId, Author, null);
        message.AddAttachment(null, "https://demo.invalid/file", "video/mp4", "ملف.mp4", -1);
        message.AddReaction(Reader, "💬");
        var first = MessageSnapshot(message);
        var second = MessageSnapshot(message);
        Assert.NotSame(first, second);
        Assert.NotSame(first.Attachments, second.Attachments);
        Assert.NotSame(first.Reactions, second.Reactions);
        Assert.NotSame(first.Attachments[0], second.Attachments[0]);
        Assert.NotSame(first.Reactions[0], second.Reactions[0]);
        Assert.Null(second.Body);
        Assert.Null(second.ParentMessageId);
        Assert.Null(second.DeletedAtUtc);
        Assert.IsType<MessageAttachmentDto[]>(first.Attachments)[0] = first.Attachments[0] with { Url = "changed" };
        Assert.IsType<MessageReactionDto[]>(first.Reactions)[0] = first.Reactions[0] with { Emoji = "changed" };
        Assert.Equal("https://demo.invalid/file", second.Attachments[0].Url);
        Assert.Equal("💬", second.Reactions[0].Emoji);
        Assert.Equal(second.Attachments[0].Url, message.Attachments[0].Url);
        Assert.Equal(second.Reactions[0].Emoji, message.Reactions[0].Emoji);
    }

    [Fact]
    public void Detached_inconsistent_pin_and_deletion_values_are_copied_without_repair()
    {
        using var db = Context("synthetic-a");
        var message = Message.Create(ChannelId, Author, "synthetic residual body");
        var entry = db.Entry(message);
        entry.Property(m => m.ReplyCount).CurrentValue = int.MaxValue;
        entry.Property(m => m.DeletedAtUtc).CurrentValue = new DateTime(638123123123123123, DateTimeKind.Unspecified);
        entry.Property(m => m.PinnedByUserId).CurrentValue = "  synthetic  ";
        entry.Property(m => m.PinnedAtUtc).CurrentValue = new DateTime(637123123123123129, DateTimeKind.Local);
        var first = MessageSnapshot(message);
        Assert.Equal("synthetic residual body", first.Body);
        Assert.False(first.IsPinned);
        Assert.Equal("  synthetic  ", first.PinnedByUserId);
        Assert.Equal(int.MaxValue, first.ReplyCount);
        Assert.Equal(DateTimeKind.Unspecified, first.DeletedAtUtc?.Kind);
        Assert.Equal(DateTimeKind.Local, first.PinnedAtUtc?.Kind);

        entry.Property(m => m.IsPinned).CurrentValue = true;
        entry.Property(m => m.PinnedByUserId).CurrentValue = null;
        entry.Property(m => m.PinnedAtUtc).CurrentValue = null;
        var second = MessageSnapshot(message);
        Assert.True(second.IsPinned);
        Assert.Null(second.PinnedByUserId);
        Assert.Null(second.PinnedAtUtc);
        Assert.Equal(EntityState.Detached, entry.State);
    }

    private static ChannelDto ChannelSnapshot(ChatChannel c, int? unread = null)
    {
        var events = c.DomainEvents.ToArray();
        var members = c.Members.Select(m => new ChannelMemberDto(m.Id, m.UserId, m.Role, m.JoinedAtUtc, m.LastReadMessageId)).ToArray();
        var expected = new ChannelDto(c.Id, c.Type, c.Name, c.Slug, c.Description, c.IsPrivate, c.CreatedByUserId,
            c.CreatedAtUtc, c.UpdatedAtUtc, c.LastMessageAtUtc, unread ?? 0, members);
        var dto = unread is int n ? c.ToDto(n) : c.ToDto();

        Assert.NotSame(dto, c.ToDto());
        Assert.Equal(expected, dto with { Members = members });
        Assert.Equal(expected.CreatedAtUtc.Kind, dto.CreatedAtUtc.Kind);
        Assert.Equal(expected.LastMessageAtUtc?.Kind, dto.LastMessageAtUtc?.Kind);
        Assert.Equal(expected.UpdatedAtUtc?.Kind, dto.UpdatedAtUtc?.Kind);
        Assert.Equal(members, Assert.IsType<ChannelMemberDto[]>(dto.Members));
        Assert.Equal(members.Select(m => m.JoinedAtUtc.Kind), dto.Members.Select(m => m.JoinedAtUtc.Kind));
        Assert.Equal(events, c.DomainEvents.ToArray());
        Assert.Equal(members, c.Members.Select(m => new ChannelMemberDto(m.Id, m.UserId, m.Role, m.JoinedAtUtc, m.LastReadMessageId)));
        return dto;
    }

    private static MessageDto MessageSnapshot(Message m)
    {
        var events = m.DomainEvents.ToArray();
        var files = m.Attachments.Select(a => new MessageAttachmentDto(a.Id, a.FileAssetId, a.Url, a.ContentType,
            a.OriginalFileName, a.SizeBytes)).ToArray();
        var reactions = m.Reactions.Select(r => new MessageReactionDto(r.Id, r.MessageId, r.UserId, r.Emoji, r.CreatedAtUtc)).ToArray();
        var expected = new MessageDto(m.Id, m.ChannelId, m.AuthorUserId, m.Body, m.ParentMessageId, m.ReplyCount,
            m.EditedAtUtc, m.DeletedAtUtc, m.CreatedAtUtc, files, reactions, m.IsPinned, m.PinnedByUserId, m.PinnedAtUtc);
        var dto = m.ToDto();

        Assert.Equal(expected, dto with { Attachments = files, Reactions = reactions });
        Assert.Equal(expected.CreatedAtUtc.Kind, dto.CreatedAtUtc.Kind);
        Assert.Equal(expected.EditedAtUtc?.Kind, dto.EditedAtUtc?.Kind);
        Assert.Equal(expected.DeletedAtUtc?.Kind, dto.DeletedAtUtc?.Kind);
        Assert.Equal(expected.PinnedAtUtc?.Kind, dto.PinnedAtUtc?.Kind);
        Assert.Equal(files, Assert.IsType<MessageAttachmentDto[]>(dto.Attachments));
        Assert.Equal(reactions, Assert.IsType<MessageReactionDto[]>(dto.Reactions));
        Assert.Equal(reactions.Select(r => r.CreatedAtUtc.Kind), dto.Reactions.Select(r => r.CreatedAtUtc.Kind));
        Assert.Equal(events, m.DomainEvents.ToArray());
        Assert.Equal(expected.Body, m.Body);
        Assert.Equal(expected.IsPinned, m.IsPinned);
        Assert.Equal(files.Select(a => a.Id), m.Attachments.Select(a => a.Id));
        Assert.Equal(reactions.Select(r => r.Id), m.Reactions.Select(r => r.Id));
        return dto;
    }

    [Fact]
    public async Task Grants_are_sequential_distinct_and_inline_with_per_occurrence_fallback()
    {
        var one = Message.Create(ChannelId, Author, "first");
        one.AddAttachment(null, "https://legacy.invalid/one", "image/png", "one", 1);
        one.AddAttachment(ChannelId, "/first", "image/png", "two", 2);
        one.AddAttachment(ParentId, "/fallback-a", "image/png", "three", 3);
        var two = Message.Create(ChannelId, Reader, null);
        two.AddAttachment(Guid.Empty, "/empty", "image/jpeg", "four", 4);
        two.AddAttachment(ChannelId, "/second", "image/jpeg", "five", 5);
        two.AddAttachment(ParentId, "/fallback-b", "image/jpeg", "six", 6);
        two.AddAttachment(two.Id, "/third", "image/jpeg", "seven", 7);
        two.AddReaction(Author, "👍");
        two.Pin(Author);
        two.SoftDelete(Reader, false);
        MessageDto[] input = [one.ToDto(), two.ToDto()];
        var originalFiles = input.SelectMany(m => m.Attachments).ToArray();
        var mediator = Substitute.For<IMediator>();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<(GetFileDownloadUrlQuery Query, CancellationToken Token)>();
        var first = new Uri("HTTPS://Grant.invalid:443/a%2Fb?demo=1");
        var third = new Uri("https://grant.invalid/final");
        mediator.ReturnsForAll<ValueTask<PresignedDownloadResponse>>(async call =>
        {
            var query = call.Arg<GetFileDownloadUrlQuery>();
            var token = call.Arg<CancellationToken>();
            calls.Add((query, token));
            if (calls.Count == 1)
            {
                firstStarted.SetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(true);
            }
            if (query.FileAssetId == ParentId)
            {
                throw new InvalidOperationException("grant unavailable");
            }
            return new PresignedDownloadResponse(query.FileAssetId == ChannelId ? first : third, DateTimeOffset.MaxValue);
        });

        var resolving = ChatAttachmentUrls.ResolveAsync(input, mediator, source.Token);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), source.Token);
        Assert.Single(calls);
        Assert.False(resolving.IsCompleted);
        release.SetResult();
        var output = await resolving.WaitAsync(TimeSpan.FromSeconds(5), source.Token);
        Assert.Equal(new[] { ChannelId, ParentId, two.Id }.Order(), calls.Select(c => c.Query.FileAssetId).Order());
        Assert.All(calls, call =>
        {
            Assert.True(call.Query.Inline);
            Assert.Equal(source.Token, call.Token);
        });
        Assert.Equal(originalFiles, input.SelectMany(m => m.Attachments));
        Assert.Equal(originalFiles.Select(f => f.Url), one.Attachments.Concat(two.Attachments).Select(a => a.Url));
        Assert.Equal(input.Length, output.Count);
        for (var i = 0; i < input.Length; i++)
        {
            Assert.Equal(input[i], output[i] with { Attachments = input[i].Attachments });
        }
        string[] urls = ["https://legacy.invalid/one", first.OriginalString, "/fallback-a", "/empty",
            first.OriginalString, "/fallback-b", third.OriginalString];
        Assert.Equal(originalFiles.Select((file, i) => file with { Url = urls[i] }), output.SelectMany(m => m.Attachments));
    }

    [Fact]
    public async Task Resolver_validates_before_cancellation_and_ignores_absent_assets()
    {
        var mediator = Substitute.For<IMediator>();
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        await Assert.ThrowsAsync<ArgumentNullException>("messages",
            () => ChatAttachmentUrls.ResolveAsync(null!, null!, canceled.Token));
        await Assert.ThrowsAsync<ArgumentNullException>("mediator",
            () => ChatAttachmentUrls.ResolveAsync([], null!, canceled.Token));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ChatAttachmentUrls.ResolveAsync([], mediator, canceled.Token));
        Assert.Equal(canceled.Token, error.CancellationToken);
        var token = TestContext.Current.CancellationToken;
        Assert.Empty(await ChatAttachmentUrls.ResolveAsync([], mediator, token));
        var message = Message.Create(ChannelId, Author, null);
        message.AddAttachment(null, "/null", "text/plain", "a", 0);
        message.AddAttachment(Guid.Empty, "/empty", "text/plain", "b", 1);
        var original = message.ToDto();
        var resolved = Assert.Single(await ChatAttachmentUrls.ResolveAsync([original], mediator, token));
        Assert.Equal(original.Attachments.ToArray(), resolved.Attachments.ToArray());
        Assert.Empty(mediator.ReceivedCalls());
    }

    [Fact]
    public async Task Grant_cancellation_interrupts_the_page_and_keeps_stored_references()
    {
        var mediator = Substitute.For<IMediator>();
        var message = Message.Create(ChannelId, Author, null);
        message.AddAttachment(ParentId, "/one", "text/plain", "a", 1);
        message.AddAttachment(ChannelId, "/two", "text/plain", "b", 2);
        var dto = message.ToDto();
        var token = TestContext.Current.CancellationToken;
        var canceled = new OperationCanceledException(token);
        mediator.ReturnsForAll<ValueTask<PresignedDownloadResponse>>(_ => ValueTask.FromException<PresignedDownloadResponse>(canceled));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ChatAttachmentUrls.ResolveAsync([dto], mediator, token));
        Assert.Same(canceled, error);
        Assert.Single(mediator.ReceivedCalls());
        Assert.Equal(new[] { "/one", "/two" }, dto.Attachments.Select(a => a.Url));
    }

    [Fact]
    public async Task Every_read_handler_rejects_missing_requests_and_an_empty_user_before_delivery()
    {
        using var db = Context("synthetic-a");
        var user = Substitute.For<ICurrentUser>();
        user.GetUserId().Returns(Guid.Empty);
        var mediator = Substitute.For<IMediator>();
        await Reject<GetChannelByIdQuery, ChannelDto>(
            new GetChannelByIdQueryHandler(db, user).Handle, new(ChannelId), "q");
        await Reject<ListMyChannelsQuery, ReadOnlyCollection<ChannelDto>>(
            new ListMyChannelsQueryHandler(db, user).Handle, new(), "q");
        await Reject<DiscoverChannelsQuery, ReadOnlyCollection<ChannelDto>>(
            new DiscoverChannelsQueryHandler(db, user).Handle, new(null), "q");
        await Reject<ListChannelMessagesQuery, ReadOnlyCollection<MessageDto>>(
            new ListChannelMessagesQueryHandler(db, user, mediator).Handle, new(ChannelId, null), "query");
        await Reject<ListMessageRepliesQuery, ReadOnlyCollection<MessageDto>>(
            new ListMessageRepliesQueryHandler(db, user, mediator).Handle, new(ParentId, null), "query");
        await Reject<GetPinnedMessagesQuery, ReadOnlyCollection<MessageDto>>(
            new GetPinnedMessagesQueryHandler(db, user, mediator).Handle, new(ChannelId), "query");
        await Reject<SearchMessagesQuery, ReadOnlyCollection<MessageDto>>(
            new SearchMessagesQueryHandler(db, user, mediator).Handle, new("synthetic", ChannelId), "query");
        Assert.Empty(mediator.ReceivedCalls());
        Assert.Empty(db.ChangeTracker.Entries());

        static async Task Reject<TQuery, TResult>(Func<TQuery, CancellationToken, ValueTask<TResult>> handle,
            TQuery query, string parameter) where TQuery : class
        {
            var token = TestContext.Current.CancellationToken;
            await Assert.ThrowsAsync<ArgumentNullException>(parameter, () => handle(null!, token).AsTask()).ConfigureAwait(true);
            var exception = await Assert.ThrowsAsync<UnauthorizedException>(() => handle(query, token).AsTask()).ConfigureAwait(true);
            Assert.Equal("no current user", exception.Message);
        }
    }

    [Fact]
    public void Activity_page_falls_back_to_creation_and_breaks_ties_by_descending_id_with_membership()
    {
        using var db = Context("synthetic-a");
        var a = ChatChannel.CreateChannel("A", null, false, Creator);
        var b = ChatChannel.CreateChannel("B", null, true, Reader);
        var c = ChatChannel.CreateChannel("C", null, false, Reader);
        var visitor = ChatChannel.CreateChannel("D", null, false, Creator);
        var when = new DateTime(638555555555555555, DateTimeKind.Utc);
        a.AddMember(Reader, Creator);
        db.Entry(a).Property(x => x.Id).CurrentValue = ChannelId;
        db.Entry(b).Property(x => x.Id).CurrentValue = ParentId;
        db.Entry(a).Property(x => x.CreatedAtUtc).CurrentValue = when.AddDays(-2);
        db.Entry(b).Property(x => x.CreatedAtUtc).CurrentValue = when;
        db.Entry(c).Property(x => x.CreatedAtUtc).CurrentValue = when.AddDays(-1);
        a.TouchLastMessage(when);
        var joined = new[] { a, visitor, c, b }.AsQueryable().ForMember(Reader);
        Assert.Equal(new[] { b, a, c }, joined.ActivityPage(1, 50));
        Assert.Equal(new[] { b, a }, joined.ActivityPage(0, 2));
        Assert.Equal(new[] { c }, joined.ActivityPage(2, 2));
        Assert.Empty(joined.ActivityPage(int.MaxValue, 200));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public void Before_page_uses_strict_id_cursor_over_creation_time_and_keeps_tombstones()
    {
        using var db = Context("synthetic-a");
        var newest = Message.Create(ChannelId, Author, "earliest ID");
        var cursor = Message.Create(ChannelId, Reader, "cursor");
        var oldest = Message.Create(ChannelId, Reader, "latest ID");
        var when = new DateTime(638555555555555555, DateTimeKind.Utc);
        db.Entry(newest).Property(m => m.Id).CurrentValue = ChannelId;
        db.Entry(cursor).Property(m => m.Id).CurrentValue = ParentId;
        db.Entry(oldest).Property(m => m.Id).CurrentValue = Guid.Parse("cccccccc-3333-4333-8333-000000000003");
        db.Entry(newest).Property(m => m.CreatedAtUtc).CurrentValue = when.AddDays(1);
        db.Entry(cursor).Property(m => m.CreatedAtUtc).CurrentValue = when;
        db.Entry(oldest).Property(m => m.CreatedAtUtc).CurrentValue = when.AddDays(-1);
        newest.SoftDelete(Author, false);
        var rows = new[] { cursor, newest, oldest }.AsQueryable();
        Assert.Equal(new[] { oldest, cursor }, rows.BeforePage(null, 2));
        Assert.Equal(new[] { newest }, rows.BeforePage(cursor.Id, 50));
        Assert.Empty(rows.BeforePage(newest.Id, 50));
        Assert.Empty(rows.BeforePage(null, 0));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public void Tenant_bound_queries_apply_the_current_scope_to_every_projected_row()
    {
        using var a = Context("synthetic-a");
        using var b = Context("synthetic-b");
        AssertScope(a, "synthetic-a", "synthetic-b");
        AssertScope(b, "synthetic-b", "synthetic-a");

        static void AssertScope(ChatDbContext db, string own, string other)
        {
            Filtered<ChatChannel>();
            Filtered<ChannelMember>();
            Filtered<Message>();
            Filtered<MessageAttachment>();
            Filtered<MessageReaction>();
            var channels = db.Channels.ForMember(Reader).ActivityPage(1, 20).ToQueryString();
            Assert.Contains("ChannelMembers", channels, StringComparison.Ordinal);
            Assert.Contains("LastMessageAtUtc", channels, StringComparison.Ordinal);
            Assert.Contains("CreatedAtUtc", channels, StringComparison.Ordinal);
            Assert.Contains("ORDER BY", channels, StringComparison.Ordinal);
            Assert.Contains("UserId", channels, StringComparison.Ordinal);
            Assert.Contains(Reader, channels, StringComparison.Ordinal);
            Assert.Contains(own, channels, StringComparison.Ordinal);
            Assert.DoesNotContain(other, channels, StringComparison.Ordinal);
            var messages = db.InChannel(ChannelId, Reader).BeforePage(ParentId, 3).ToQueryString();
            Assert.Contains("ChannelMembers", messages, StringComparison.Ordinal);
            Assert.Contains("ChannelId", messages, StringComparison.Ordinal);
            Assert.Contains(Reader, messages, StringComparison.Ordinal);
            Assert.Contains(own, messages, StringComparison.Ordinal);
            Assert.DoesNotContain(other, messages, StringComparison.Ordinal);
            Assert.Contains(" < ", messages, StringComparison.Ordinal);
            Assert.Contains(" DESC", messages, StringComparison.Ordinal);
            Assert.Empty(db.ChangeTracker.Entries());

            void Filtered<T>() where T : class
            {
                var set = db.Set<T>().IgnoreAutoIncludes();
                var tenant = db.Model.FindEntityType(typeof(T))!.FindProperty("TenantId")!;
                Assert.True(tenant.IsShadowProperty());
                Assert.False(tenant.IsNullable);
                var sql = set.Select(x => EF.Property<Guid>(x, "Id")).ToQueryString();
                Assert.Contains(own, sql, StringComparison.Ordinal);
                Assert.DoesNotContain(other, sql, StringComparison.Ordinal);
                Assert.Matches("WHERE .*\"TenantId\" = ", sql);
                if (typeof(T) == typeof(ChatChannel))
                {
                    Assert.Contains("IsDeleted", sql, StringComparison.Ordinal);
                }
                if (typeof(T) == typeof(Message))
                {
                    Assert.DoesNotContain("DeletedAtUtc", sql, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void A_null_child_in_an_invalid_detached_graph_fails_during_projection()
    {
        using var db = Context("synthetic-a");
        var channel = ChatChannel.CreateChannel("Broken member graph", null, false, Creator);
        var files = Message.Create(ChannelId, Author, "broken attachment graph");
        var reactions = Message.Create(ChannelId, Reader, "broken reaction graph");

        // Use the public EF navigation accessor to introduce an impossible persisted child.
        AddNull<ChannelMember>(channel, nameof(ChatChannel.Members));
        AddNull<MessageAttachment>(files, nameof(Message.Attachments));
        AddNull<MessageReaction>(reactions, nameof(Message.Reactions));
        Assert.Throws<NullReferenceException>(() => channel.ToDto());
        Assert.Throws<NullReferenceException>(() => files.ToDto());
        Assert.Throws<NullReferenceException>(() => reactions.ToDto());
        Assert.Empty(db.ChangeTracker.Entries());

        void AddNull<T>(object owner, string navigation) where T : class
        {
            var accessor = db.Entry(owner).Collection(navigation).Metadata.GetCollectionAccessor()!;
            var children = Assert.IsAssignableFrom<ICollection<T>>(accessor.GetOrCreate(owner, forMaterialization: true));
            children.Add(null!);
        }
    }

    [Fact]
    public async Task Search_without_a_tenant_returns_no_results_or_file_grants()
    {
        using var db = Context(null);
        var user = Substitute.For<ICurrentUser>();
        user.GetUserId().Returns(ParentId);
        var mediator = Substitute.For<IMediator>();
        var handler = new SearchMessagesQueryHandler(db, user, mediator);
        var page = await handler.Handle(new SearchMessagesQuery("synthetic"), TestContext.Current.CancellationToken);
        Assert.Empty(page);
        Assert.Empty(mediator.ReceivedCalls());
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public void Channel_and_message_query_defaults_and_validation_boundaries_match_each_read()
    {
        var mine = new ListMyChannelsQuery();
        var discover = new DiscoverChannelsQuery(null);
        var posts = new ListChannelMessagesQuery(ChannelId, null);
        var replies = new ListMessageRepliesQuery(ParentId, null);
        var search = new SearchMessagesQuery("example");
        Assert.Equal((1, 50), (mine.Page, mine.PageSize));
        Assert.Equal((1, 50), (discover.Page, discover.PageSize));
        Assert.Equal(50, posts.PageSize);
        Assert.Equal(50, replies.PageSize);
        Assert.Equal((1, 50), (search.Page, search.PageSize));
        Assert.Null(search.ChannelId);

        var membership = new ListMyChannelsQueryValidator();
        var discovery = new DiscoverChannelsQueryValidator();
        var timeline = new ListChannelMessagesQueryValidator();
        var thread = new ListMessageRepliesQueryValidator();
        var text = new SearchMessagesQueryValidator();
        Assert.False(membership.Validate(mine with { Page = 0 }).IsValid);
        Assert.False(discovery.Validate(discover with { Page = 0 }).IsValid);
        Assert.True(discovery.Validate(discover with { Search = new string('x', 200) }).IsValid);
        Assert.False(discovery.Validate(discover with { Search = new string('x', 201) }).IsValid);
        Assert.False(timeline.Validate(posts with { ChannelId = Guid.Empty }).IsValid);
        Assert.False(thread.Validate(replies with { ParentMessageId = Guid.Empty }).IsValid);
        Assert.False(text.Validate(search with { Q = "  " }).IsValid);
        Assert.True(text.Validate(search with { Q = new string('x', 500) }).IsValid);
        Assert.False(text.Validate(search with { Q = new string('x', 501) }).IsValid);
        Assert.False(text.Validate(search with { Page = 0 }).IsValid);
        foreach (var size in new[] { 0, 1, 100, 101, 200, 201 })
        {
            var valid = size is >= 1 and <= 200;
            Assert.Equal(valid, membership.Validate(mine with { PageSize = size }).IsValid);
            Assert.Equal(valid, discovery.Validate(discover with { PageSize = size }).IsValid);
            Assert.Equal(valid, timeline.Validate(posts with { PageSize = size, Before = ParentId }).IsValid);
            Assert.Equal(valid, thread.Validate(replies with { PageSize = size, Before = ChannelId }).IsValid);
            Assert.Equal(size is >= 1 and <= 100, text.Validate(search with { PageSize = size }).IsValid);
        }
    }


    private static ChatDbContext Context(string? tenantId)
    {
        var tenant = tenantId is null ? null : new AppTenantInfo(tenantId, tenantId);
        var scope = new MultiTenantContext<AppTenantInfo>(tenant);
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(scope);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(scope);
        var options = new DbContextOptionsBuilder<ChatDbContext>().UseNpgsql().Options;
        return new ChatDbContext(accessor, options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
    }
}
