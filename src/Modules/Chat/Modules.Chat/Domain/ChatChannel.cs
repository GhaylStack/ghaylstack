using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Domain.Events;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class ChatChannel : AggregateRoot<Guid>, ISoftDeletable
{
    private readonly List<ChannelMember> _members = [];

    private ChatChannel()
    {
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
    public IReadOnlyList<ChannelMember> Members => _members.AsReadOnly();

    public static ChatChannel CreateChannel(string name, string? description, bool isPrivate, string creatorUserId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorUserId);
        var channel = NewChannel(ChannelType.Channel, creatorUserId, isPrivate);
        channel.ApplyName(name, description);
        channel.Enroll(creatorUserId, ChannelMemberRole.Admin);
        channel.RecordCreation();
        return channel;
    }

    public static ChatChannel CreateDirect(string userAId, string userBId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userAId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userBId);
        int order = string.CompareOrdinal(userAId, userBId);
        if (order == 0)
        {
            throw new ArgumentException("A direct conversation requires two different users.", nameof(userBId));
        }

        var direct = NewChannel(ChannelType.DirectMessage, userAId, true);
        direct.DirectKey = order < 0 ? $"{userAId}:{userBId}" : $"{userBId}:{userAId}";
        direct.Enroll(userAId, ChannelMemberRole.Member);
        direct.Enroll(userBId, ChannelMemberRole.Member);
        direct.RecordCreation();
        return direct;
    }

    public static ChatChannel CreateGroupDm(IReadOnlyList<string> userIds, string creatorUserId)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentException.ThrowIfNullOrWhiteSpace(creatorUserId);
        // The input count is part of the factory contract. Enrollment itself is unique per subject.
        if (userIds.Count < 3)
        {
            throw new ArgumentException("A group conversation requires at least three entries.", nameof(userIds));
        }

        var group = NewChannel(ChannelType.GroupMessage, creatorUserId, true);
        HashSet<string> enrolled = new(StringComparer.Ordinal);
        foreach (string userId in userIds)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(userId);
            if (enrolled.Add(userId))
            {
                var role = string.Equals(userId, creatorUserId, StringComparison.Ordinal)
                    ? ChannelMemberRole.Admin
                    : ChannelMemberRole.Member;
                group.Enroll(userId, role);
            }
        }

        group.RecordCreation();
        return group;
    }

    public void Rename(string name, string? description)
    {
        RequireNamedChannel();
        ApplyName(name, description);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetPrivate(bool isPrivate)
    {
        RequireNamedChannel();
        IsPrivate = isPrivate;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public ChannelMember AddMember(
        string userId,
        string addedByUserId,
        ChannelMemberRole role = ChannelMemberRole.Member)
    {
        RequireMutableMembership(userId);
        if (FindMember(userId) is not null)
        {
            throw new InvalidOperationException("The user already belongs to this channel.");
        }

        var member = Enroll(userId, role);
        var now = DateTimeOffset.UtcNow;
        UpdatedAtUtc = now.UtcDateTime;
        AddDomainEvent(new ChannelMemberAddedDomainEvent(Id, userId, addedByUserId, Guid.CreateVersion7(), now));
        return member;
    }

    public void RemoveMember(string userId, string removedByUserId)
    {
        RequireMutableMembership(userId);
        var member = RequireMember(userId);
        _members.Remove(member);
        var now = DateTimeOffset.UtcNow;
        UpdatedAtUtc = now.UtcDateTime;
        AddDomainEvent(new ChannelMemberRemovedDomainEvent(Id, userId, removedByUserId, Guid.CreateVersion7(), now));
    }

    public void MarkRead(string userId, Guid messageId) => RequireMember(userId).MarkRead(messageId);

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

        var now = DateTimeOffset.UtcNow;
        IsDeleted = true;
        DeletedBy = deletedByUserId;
        DeletedOnUtc = now;
        UpdatedAtUtc = now.UtcDateTime;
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

    private static ChatChannel NewChannel(ChannelType type, string creator, bool isPrivate) => new()
    {
        Id = Guid.CreateVersion7(),
        Type = type,
        CreatedByUserId = creator,
        CreatedAtUtc = DateTime.UtcNow,
        IsPrivate = isPrivate,
    };

    private void RecordCreation() =>
        AddDomainEvent(new ChannelCreatedDomainEvent(
            Id, Type, Name, CreatedByUserId, Guid.CreateVersion7(), DateTimeOffset.UtcNow));

    private ChannelMember Enroll(string userId, ChannelMemberRole role)
    {
        var member = ChannelMember.Create(Id, userId, role);
        _members.Add(member);
        return member;
    }

    private ChannelMember? FindMember(string userId) =>
        _members.Find(member => string.Equals(member.UserId, userId, StringComparison.Ordinal));

    private ChannelMember RequireMember(string userId) =>
        FindMember(userId) ?? throw new InvalidOperationException("The user does not belong to this channel.");

    private void RequireMutableMembership(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (Type == ChannelType.DirectMessage)
        {
            throw new InvalidOperationException("A direct conversation has a fixed pair of participants.");
        }
    }

    private void RequireNamedChannel()
    {
        if (Type != ChannelType.Channel)
        {
            throw new InvalidOperationException("Only a named channel can change its details or privacy.");
        }
    }

    private void ApplyName(string name, string? description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
        Description = description?.Trim();
        Slug = BuildSlug(Name);
    }

    private static string BuildSlug(string name)
    {
        StringBuilder slug = new(name.Length);
        bool separator = false;
        foreach (Rune character in name.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(character))
            {
                separator = slug.Length > 0;
                continue;
            }

            if (separator)
            {
                slug.Append('-');
                separator = false;
            }

            slug.Append(Rune.ToLowerInvariant(character));
        }

        return slug.ToString();
    }
}
