using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Domain.Events;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class ChatChannel : AggregateRoot<Guid>, ISoftDeletable
{
    private readonly record struct InitialMember(string UserId, ChannelMemberRole Role = ChannelMemberRole.Member);

    private readonly List<ChannelMember> _members = [];
    private readonly IReadOnlyList<ChannelMember> _membershipView;

    private ChatChannel()
    {
        _membershipView = _members.AsReadOnly();
    }

    private ChatChannel(
        ChannelType kind,
        string creator,
        IReadOnlyList<InitialMember> participants,
        bool isPrivate,
        string? directKey = null,
        (string Name, string? Description, string Slug)? details = null) : this()
    {
        var created = DateTimeOffset.UtcNow;
        Id = Guid.CreateVersion7(created);
        CreatedAtUtc = created.UtcDateTime;
        CreatedByUserId = creator;
        Type = kind;
        IsPrivate = isPrivate;
        DirectKey = directKey;
        if (details is { } text)
        {
            (Name, Description, Slug) = text;
        }

        _members.EnsureCapacity(participants.Count);
        foreach (var participant in participants)
        {
            _members.Add(ChannelMember.Create(Id, participant.UserId, participant.Role));
        }

        AddDomainEvent(new ChannelCreatedDomainEvent(Id, kind, Name, creator, Guid.CreateVersion7(created), created));
    }

    public ChannelType Type { get; private set; }
    public string? Name { get; private set; }
    public string? Slug { get; private set; }
    public string? Description { get; private set; }
    public bool IsPrivate { get; private set; }
    public string? DirectKey { get; private set; }
    public string CreatedByUserId { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public DateTime? LastMessageAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }
    public IReadOnlyList<ChannelMember> Members => _membershipView;

    public static ChatChannel CreateChannel(string name, string? description, bool isPrivate, string creatorUserId)
    {
        var admin = CreatorMembership(creatorUserId);
        return new ChatChannel(
            ChannelType.Channel, creatorUserId, [admin], isPrivate,
            details: NormalizeDetails(name, description));
    }

    public static ChatChannel CreateDirect(string userAId, string userBId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userAId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userBId);

        var key = string.CompareOrdinal(userAId, userBId) switch
        {
            < 0 => string.Concat(userAId, ":", userBId),
            > 0 => string.Concat(userBId, ":", userAId),
            _ => throw new ArgumentException("A direct conversation requires two different users.", nameof(userBId))
        };

        return new ChatChannel(
            ChannelType.DirectMessage, userAId, [new InitialMember(userAId), new InitialMember(userBId)],
            isPrivate: true, directKey: key);
    }

    public static ChatChannel CreateGroupDm(IReadOnlyList<string> userIds, string creatorUserId)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var admin = CreatorMembership(creatorUserId);
        var participants = PrepareGroupMembers(userIds, admin);
        return new ChatChannel(ChannelType.GroupMessage, creatorUserId, participants, isPrivate: true);
    }

    private static InitialMember CreatorMembership(string creatorUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorUserId);
        return new InitialMember(creatorUserId, ChannelMemberRole.Admin);
    }

    private static List<InitialMember> PrepareGroupMembers(IReadOnlyList<string> userIds, InitialMember admin)
    {
        // Eligibility uses the supplied entry count, even when several entries belong to one user.
        if (userIds.Count < 3)
        {
            throw new ArgumentException("A group conversation requires at least three entries.", nameof(userIds));
        }

        var participants = new List<InitialMember>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var userId in userIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            if (seen.Add(userId))
            {
                var role = StringComparer.Ordinal.Equals(userId, admin.UserId) ? admin.Role : ChannelMemberRole.Member;
                participants.Add(new InitialMember(userId, role));
            }
        }

        return participants;
    }

    public void Rename(string name, string? description)
    {
        RequireNamedChannel();
        (Name, Description, Slug) = NormalizeDetails(name, description);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetPrivate(bool isPrivate)
    {
        RequireNamedChannel();
        IsPrivate = isPrivate;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    private void RequireNamedChannel()
    {
        if (Type != ChannelType.Channel)
        {
            throw new InvalidOperationException("Only a named channel can change its details or privacy.");
        }
    }

    private static (string Name, string? Description, string Slug) NormalizeDetails(string name, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var title = name.Trim();
        var slug = new StringBuilder(title.Length);
        Span<char> buffer = stackalloc char[2];
        var separatorPending = false;
        foreach (var scalar in title.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(scalar))
            {
                separatorPending = slug.Length > 0;
                continue;
            }

            if (separatorPending)
            {
                slug.Append('-');
                separatorPending = false;
            }

            var length = Rune.ToLowerInvariant(scalar).EncodeToUtf16(buffer);
            slug.Append(buffer[..length]);
        }

        return (title, description?.Trim(), slug.ToString());
    }

    public ChannelMember AddMember(string userId, string addedByUserId, ChannelMemberRole role = ChannelMemberRole.Member)
    {
        RequireMutableMembership(userId);
        if (IndexOfMember(userId) >= 0)
        {
            throw new InvalidOperationException("The user already belongs to this channel.");
        }

        var member = ChannelMember.Create(Id, userId, role);
        _members.Add(member);
        RecordMembershipChange(userId, addedByUserId, added: true);
        return member;
    }

    public void RemoveMember(string userId, string removedByUserId)
    {
        RequireMutableMembership(userId);
        _members.RemoveAt(RequireMemberIndex(userId));
        RecordMembershipChange(userId, removedByUserId, added: false);
    }

    public void MarkRead(string userId, Guid messageId)
    {
        _members[RequireMemberIndex(userId)].MarkRead(messageId);
    }

    private void RequireMutableMembership(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (Type == ChannelType.DirectMessage)
        {
            throw new InvalidOperationException("A direct conversation has a fixed pair of participants.");
        }
    }

    private int IndexOfMember(string userId)
    {
        for (var index = 0; index < _members.Count; index++)
        {
            if (StringComparer.Ordinal.Equals(_members[index].UserId, userId))
            {
                return index;
            }
        }

        return -1;
    }

    private int RequireMemberIndex(string userId)
    {
        var index = IndexOfMember(userId);
        return index >= 0 ? index : throw new InvalidOperationException("The user does not belong to this channel.");
    }

    private void RecordMembershipChange(string userId, string actor, bool added)
    {
        var occurred = DateTimeOffset.UtcNow;
        var eventId = Guid.CreateVersion7(occurred);
        IDomainEvent change = added
            ? new ChannelMemberAddedDomainEvent(Id, userId, actor, eventId, occurred)
            : new ChannelMemberRemovedDomainEvent(Id, userId, actor, eventId, occurred);
        UpdatedAtUtc = occurred.UtcDateTime;
        AddDomainEvent(change);
    }

    public void TouchLastMessage(DateTime utcNow)
    {
        LastMessageAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public void Archive(string deletedByUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deletedByUserId);
        SetArchiveState(deletedByUserId);
    }

    public void Restore() => SetArchiveState(null);

    private void SetArchiveState(string? deletedBy)
    {
        var archived = deletedBy is not null;
        if (archived == IsDeleted)
        {
            return;
        }

        var changed = DateTimeOffset.UtcNow;
        IsDeleted = archived;
        DeletedBy = deletedBy;
        DeletedOnUtc = archived ? changed : null;
        UpdatedAtUtc = changed.UtcDateTime;
    }
}
