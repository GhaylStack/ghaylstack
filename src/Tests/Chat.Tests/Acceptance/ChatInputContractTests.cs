using System.Globalization;
using System.Reflection;
using Chat.Tests.Support;
using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Domain.Events;
using GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage;

namespace Chat.Tests.Acceptance;

public sealed class ChatInputContractTests
{
    [Fact]
    public void Channel_and_reaction_materialization_is_private_and_does_not_create_business_state()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var type in new[] { typeof(ChatChannel), typeof(MessageReaction) })
        {
            Assert.True(type.IsPublic && type.IsSealed);
            Assert.Empty(type.GetConstructors());
            var ctor = type.GetConstructor(instance, null, Type.EmptyTypes, null);
            Assert.NotNull(ctor);
            Assert.True(ctor.IsPrivate);
            foreach (var field in type.GetProperties(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public))
            {
                Assert.True(field.GetMethod?.IsPublic);
                if (field.Name == nameof(ChatChannel.Members))
                    Assert.Null(field.SetMethod);
                else
                    Assert.True(field.SetMethod?.IsPrivate);
            }
        }

        var channel = Assert.IsType<ChatChannel>(Activator.CreateInstance(typeof(ChatChannel), nonPublic: true));
        Assert.Equal(Guid.Empty, channel.Id);
        Assert.Equal(string.Empty, channel.CreatedByUserId);
        Assert.Empty(channel.Members);
        Assert.Empty(channel.DomainEvents);
        var factory = typeof(MessageReaction).GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.True(factory?.IsAssembly);
        var row = Assert.IsType<MessageReaction>(Activator.CreateInstance(typeof(MessageReaction), nonPublic: true));
        Assert.Equal(Guid.Empty, row.Id);
        Assert.Equal(Guid.Empty, row.MessageId);
        Assert.Equal(string.Empty, row.UserId);
        Assert.Equal(string.Empty, row.Emoji);
        Assert.Equal(default, row.CreatedAtUtc);
        Assert.Empty(row.DomainEvents);
    }

    [Fact]
    public void Group_validation_prioritizes_list_creator_raw_count_and_then_individual_entries()
    {
        Assert.Throws<ArgumentNullException>("userIds", () => ChatChannel.CreateGroupDm(null!, null!));
        Assert.Throws<ArgumentException>("creatorUserId", () => ChatChannel.CreateGroupDm([], "\u2003"));
        var shortList = Assert.Throws<ArgumentException>("userIds", () => ChatChannel.CreateGroupDm([null!, ""], "a"));
        Assert.StartsWith("A group conversation requires at least three entries.", shortList.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>("userId", () => ChatChannel.CreateGroupDm(["a", "a", null!, ""], "a"));
        Assert.Throws<ArgumentException>("userId", () => ChatChannel.CreateGroupDm(["a", "\t", null!], "a"));

        var group = ChatChannel.CreateGroupDm(userIds: [" A ", " A ", " A "], creatorUserId: "A");
        var person = Assert.Single(group.Members);
        Assert.Equal(" A ", person.UserId);
        Assert.Equal(ChannelMemberRole.Member, person.Role);
        Assert.Equal(group.Id, person.ChannelId);
        Assert.Null(group.UpdatedAtUtc);
        var created = Assert.IsType<ChannelCreatedDomainEvent>(Assert.Single(group.DomainEvents));
        Assert.Equal((group.Id, ChannelType.GroupMessage, "A"), (created.ChannelId, created.Type, created.CreatedByUserId));
        Assert.Null(created.Name);
        Assert.Null(group.DirectKey);
        Assert.Equal(TimeSpan.Zero, created.OccurredOnUtc.Offset);
        Guid[] ids = [created.EventId, group.Id, person.Id];
        Assert.Distinct(ids);
        Assert.All(ids, id => Assert.Equal(7, id.Version));
    }

    [Fact]
    public void Pair_restrictions_follow_subject_checks_and_precede_name_checks()
    {
        Assert.Throws<ArgumentNullException>("userAId", () => ChatChannel.CreateDirect(null!, null!));
        Assert.Throws<ArgumentException>("userBId", () => ChatChannel.CreateDirect("owner", "  "));
        var same = Assert.Throws<ArgumentException>("userBId", () => ChatChannel.CreateDirect("x", "x"));
        Assert.StartsWith("A direct conversation requires two different users.", same.Message, StringComparison.Ordinal);
        var pair = ChatChannel.CreateDirect("a ", "A ");
        Assert.Equal("A :a ", pair.DirectKey);
        Assert.Equal("a ", pair.CreatedByUserId);
        Assert.Throws<ArgumentException>("userId", () => pair.AddMember(" ", "a "));
        Assert.Throws<ArgumentNullException>("userId", () => pair.RemoveMember(null!, "a "));
        var refusal = Assert.Throws<InvalidOperationException>(() => pair.Rename(null!, null));
        Assert.Equal("Only a named channel can change its details or privacy.", refusal.Message);
        Assert.Null(pair.UpdatedAtUtc);
        Assert.Single(pair.DomainEvents);
    }

    [Fact]
    public void Group_membership_events_capture_the_actual_actor_and_time_and_archive_preserves_the_first_actor()
    {
        var room = ChatChannel.CreateGroupDm(["owner", "m", "n"], "owner");
        room.ClearDomainEvents();
        var members = room.Members;
        var guest = room.AddMember("helper", " actor ", ChannelMemberRole.Admin);
        var add = Assert.IsType<ChannelMemberAddedDomainEvent>(Assert.Single(room.DomainEvents));
        Assert.Equal((room.Id, guest.UserId, " actor "), (add.ChannelId, add.AddedUserId, add.AddedByUserId));
        Assert.Equal(add.OccurredOnUtc.UtcDateTime, room.UpdatedAtUtc);
        room.RemoveMember("owner", "helper");
        var remove = Assert.IsType<ChannelMemberRemovedDomainEvent>(room.DomainEvents.Last());
        Assert.Equal((room.Id, "owner", "helper"), (remove.ChannelId, remove.RemovedUserId, remove.RemovedByUserId));
        Assert.Equal(remove.OccurredOnUtc.UtcDateTime, room.UpdatedAtUtc);
        Assert.Equal(7, remove.EventId.Version);
        Assert.Equal(7, add.EventId.Version);
        Assert.NotEqual(add.EventId, remove.EventId);
        Assert.Equal(["m", "n", "helper"], members.Select(m => m.UserId));
        room.Archive("helper");
        var deleted = Assert.IsType<DateTimeOffset>(room.DeletedOnUtc);
        Assert.Throws<ArgumentException>("deletedByUserId", () => room.Archive(" "));
        room.Archive("other");
        Assert.Equal("helper", room.DeletedBy);
        Assert.Equal(deleted, room.DeletedOnUtc);
        Assert.Equal(deleted.UtcDateTime, room.UpdatedAtUtc);
        room.Restore();
        Assert.Null(room.DeletedBy);
        Assert.Null(room.DeletedOnUtc);
        Assert.False(room.IsDeleted);
        var restored = room.UpdatedAtUtc;
        room.Restore();
        Assert.Equal(restored, room.UpdatedAtUtc);
        Assert.Collection(room.DomainEvents, first => Assert.Same(add, first), last => Assert.Same(remove, last));
    }

    [Fact]
    public void Reaction_factory_validates_in_order_but_neither_normalizes_nor_deduplicates_rows()
    {
        Assert.Throws<ArgumentNullException>("userId", () => MessageReaction.Create(Guid.Empty, null!, ""));
        Assert.Throws<ArgumentException>("userId", () => MessageReaction.Create(Guid.Empty, "\t", null!));
        Assert.Throws<ArgumentNullException>("emoji", () => MessageReaction.Create(Guid.Empty, "a", null!));
        Assert.Throws<ArgumentException>("emoji", () => MessageReaction.Create(Guid.Empty, "a", "\u3000"));
        string actor = " " + new string('a', 64);
        string symbol = new string('س', 65) + "\uFE0F ";
        var before = DateTime.UtcNow;
        var first = MessageReaction.Create(messageId: Guid.Empty, userId: actor, emoji: symbol);
        var second = MessageReaction.Create(Guid.Empty, actor, symbol);
        Assert.NotEqual(first.Id, second.Id);
        Assert.All(new[] { first, second }, row =>
        {
            Assert.Equal(7, row.Id.Version);
            Assert.Equal((Guid.Empty, actor, symbol), (row.MessageId, row.UserId, row.Emoji));
            Assert.Equal(DateTimeKind.Utc, row.CreatedAtUtc.Kind);
            Assert.InRange(row.CreatedAtUtc, before, DateTime.UtcNow);
            Assert.Empty(row.DomainEvents);
        });
    }

    [Fact]
    public async Task Body_errors_follow_the_current_language_and_distinguish_missing_attachments_from_an_empty_list()
    {
        var validator = new SendMessageCommandValidator(ChatResourcesLocalizerFactory.Create());
        var request = new SendMessageCommand(Guid.Empty, new string(' ', 32769), Guid.Empty, null!);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var (culture, expected) in new[]
            {
                ("en-US", "Either a body or an attachment is required."),
                ("ar-OM", "محتوى الرسالة أو المرفق مطلوب.")
            })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                var result = await validator.ValidateAsync(request, TestContext.Current.CancellationToken);
                Assert.Equal(["ChannelId", "Body", "Body", "Attachments"], result.Errors.Select(e => e.PropertyName));
                Assert.Equal(["NotEmptyValidator", "NotEmptyValidator", "MaximumLengthValidator", "NotNullValidator"],
                    result.Errors.Select(e => e.ErrorCode));
                Assert.Equal(expected, result.Errors[1].ErrorMessage);
                Assert.Equal(request.Body, result.Errors[2].AttemptedValue);
                Assert.Equal(32768, result.Errors[2].FormattedMessagePlaceholderValues["MaxLength"]);
                var empty = request with { ChannelId = Guid.NewGuid(), Attachments = [], Body = null };
                var withoutFiles = await validator.ValidateAsync(empty, TestContext.Current.CancellationToken);
                Assert.Equal(expected, Assert.Single(withoutFiles.Errors).ErrorMessage);
                var atLimit = empty with { Body = new string('x', 32766) + "🌱" };
                Assert.True((await validator.ValidateAsync(atLimit, TestContext.Current.CancellationToken)).IsValid);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Invalid_files_suppress_missing_body_but_preserve_body_length_count_and_sparse_child_failures()
    {
        var validator = new SendMessageCommandValidator(ChatResourcesLocalizerFactory.Create());
        var valid = new SendMessageAttachmentInput(Guid.Empty, "file", "type", "name", long.MaxValue);
        var files = Enumerable.Repeat(valid, 11).ToArray();
        files[1] = null!;
        files[8] = new(null, new string(' ', 2049), null!, new string('f', 511) + "🌱", -1);
        var request = new SendMessageCommand(Guid.NewGuid(), new string(' ', 32769), Guid.Empty, files);
        var errors = validator.Validate(request).Errors;
        (string Path, string Code)[] expected =
        [
            ("Body", "MaximumLengthValidator"),
            ("Attachments.Count", "LessThanOrEqualValidator"),
            ("Attachments[1]", "NotNullValidator"),
            ("Attachments[8].Url", "NotEmptyValidator"),
            ("Attachments[8].Url", "MaximumLengthValidator"),
            ("Attachments[8].ContentType", "NotEmptyValidator"),
            ("Attachments[8].FileName", "MaximumLengthValidator"),
            ("Attachments[8].SizeBytes", "GreaterThanOrEqualValidator")
        ];
        Assert.Equal(expected, errors.Select(error => (error.PropertyName, error.ErrorCode)));
        Assert.Equal(11, errors[1].AttemptedValue);
        Assert.Equal(10, errors[1].FormattedMessagePlaceholderValues["ComparisonValue"]);
        Assert.Null(errors[2].AttemptedValue);
        Assert.Equal(513, errors[6].FormattedMessagePlaceholderValues["TotalLength"]);
        Assert.Equal(0L, errors[7].FormattedMessagePlaceholderValues["ComparisonValue"]);
        Assert.Equal(-1L, errors[7].AttemptedValue);
        var selected = validator.Validate(request, options => options.IncludeProperties("Body"));
        Assert.Equal("MaximumLengthValidator", Assert.Single(selected.Errors).ErrorCode);
        Assert.True(validator.Validate(request with { Body = null, Attachments = [valid] }).IsValid);
    }
}
