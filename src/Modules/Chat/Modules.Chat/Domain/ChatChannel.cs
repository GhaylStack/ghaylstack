using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Domain.Events;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class ChatChannel : AggregateRoot<Guid>, ISoftDeletable
{
    private readonly List<ChannelMember> _members = [];
    private readonly IReadOnlyList<ChannelMember> _membershipView;

    private ChatChannel()
    {
        _membershipView = _members.AsReadOnly();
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
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorUserId);
        var channel = Start(ChannelType.Channel, isPrivate, creatorUserId);
        channel.AssignDetails(name, description);
        channel.AppendMember(creatorUserId, ChannelMemberRole.Admin);
        return channel.CompleteCreation();
    }

    public static ChatChannel CreateDirect(string userAId, string userBId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userAId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userBId);

        var order = string.CompareOrdinal(userAId, userBId);
        if (order == 0)
        {
            throw new ArgumentException("A direct conversation requires two different users.", nameof(userBId));
        }

        var channel = Start(ChannelType.DirectMessage, true, userAId);
        channel.DirectKey = order < 0 ? $"{userAId}:{userBId}" : $"{userBId}:{userAId}";
        channel.AppendMember(userAId, ChannelMemberRole.Member);
        channel.AppendMember(userBId, ChannelMemberRole.Member);
        return channel.CompleteCreation();
    }

    public static ChatChannel CreateGroupDm(IReadOnlyList<string> userIds, string creatorUserId)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorUserId);
        if (userIds.Count < 3)
        {
            throw new ArgumentException("A group conversation requires at least three entries.", nameof(userIds));
        }

        var channel = Start(ChannelType.GroupMessage, true, creatorUserId);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var userId in userIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            if (seen.Add(userId))
            {
                var role = string.Equals(userId, creatorUserId, StringComparison.Ordinal)
                    ? ChannelMemberRole.Admin
                    : ChannelMemberRole.Member;
                channel.AppendMember(userId, role);
            }
        }

        return channel.CompleteCreation();
    }

    public void Rename(string name, string? description)
    {
        RequireNamedChannel();
        AssignDetails(name, description);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetPrivate(bool isPrivate)
    {
        RequireNamedChannel();
        IsPrivate = isPrivate;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public ChannelMember AddMember(string userId, string addedByUserId, ChannelMemberRole role = ChannelMemberRole.Member)
    {
        RequireMutableMembership(userId);
        if (IndexOfMember(userId) >= 0)
        {
            throw new InvalidOperationException("The user already belongs to this channel.");
        }

        var member = AppendMember(userId, role);
        var addedAt = DateTimeOffset.UtcNow;
        UpdatedAtUtc = addedAt.UtcDateTime;
        AddDomainEvent(new ChannelMemberAddedDomainEvent(Id, userId, addedByUserId, Guid.CreateVersion7(), addedAt));
        return member;
    }

    public void RemoveMember(string userId, string removedByUserId)
    {
        RequireMutableMembership(userId);
        _members.RemoveAt(RequireMemberIndex(userId));
        var removedAt = DateTimeOffset.UtcNow;
        UpdatedAtUtc = removedAt.UtcDateTime;
        AddDomainEvent(new ChannelMemberRemovedDomainEvent(Id, userId, removedByUserId, Guid.CreateVersion7(), removedAt));
    }

    public void MarkRead(string userId, Guid messageId)
    {
        _members[RequireMemberIndex(userId)].MarkRead(messageId);
    }

    public void TouchLastMessage(DateTime utcNow)
    {
        LastMessageAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }

    public void Archive(string deletedByUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deletedByUserId);
        if (IsDeleted)
        {
            return;
        }

        var archivedAt = DateTimeOffset.UtcNow;
        IsDeleted = true;
        DeletedBy = deletedByUserId;
        DeletedOnUtc = archivedAt;
        UpdatedAtUtc = archivedAt.UtcDateTime;
    }

    public void Restore()
    {
        if (!IsDeleted)
        {
            return;
        }

        IsDeleted = false;
        DeletedBy = null;
        DeletedOnUtc = null;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    private static ChatChannel Start(ChannelType type, bool isPrivate, string creatorUserId) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Type = type,
            IsPrivate = isPrivate,
            CreatedByUserId = creatorUserId,
            CreatedAtUtc = DateTime.UtcNow
        };

    private ChatChannel CompleteCreation()
    {
        AddDomainEvent(new ChannelCreatedDomainEvent(
            Id, Type, Name, CreatedByUserId, Guid.CreateVersion7(), new DateTimeOffset(CreatedAtUtc)));
        return this;
    }

    private void RequireNamedChannel()
    {
        if (Type != ChannelType.Channel)
        {
            throw new InvalidOperationException("Only a named channel can change its details or privacy.");
        }
    }

    private void AssignDetails(string name, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmedName = name.Trim();
        Slug = BuildSlug(trimmedName);
        Name = trimmedName;
        Description = description?.Trim();
    }

    private static string BuildSlug(string name)
    {
        var slug = new StringBuilder(name.Length);
        Span<char> buffer = stackalloc char[2];
        var separatorPending = false;
        foreach (var scalar in name.EnumerateRunes())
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

        return slug.ToString();
    }

    private void RequireMutableMembership(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (Type == ChannelType.DirectMessage)
        {
            throw new InvalidOperationException("A direct conversation has a fixed pair of participants.");
        }
    }

    private int IndexOfMember(string userId) =>
        _members.FindIndex(member => string.Equals(member.UserId, userId, StringComparison.Ordinal));

    private int RequireMemberIndex(string userId)
    {
        var index = IndexOfMember(userId);
        return index >= 0 ? index : throw new InvalidOperationException("The user does not belong to this channel.");
    }

    private ChannelMember AppendMember(string userId, ChannelMemberRole role)
    {
        var member = ChannelMember.Create(Id, userId, role);
        _members.Add(member);
        return member;
    }
}
