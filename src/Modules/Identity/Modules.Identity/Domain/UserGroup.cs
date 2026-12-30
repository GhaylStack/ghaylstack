using System.Text.Json.Serialization;

namespace GhaylStack.Modules.Identity.Domain;

public class UserGroup
{
    private UserGroup(string userId, Guid groupId, DateTime addedAt, string? addedBy)
    {
        UserId = userId;
        GroupId = groupId;
        AddedAt = addedAt;
        AddedBy = addedBy;
    }

    public string UserId { get; private set; }
    public Guid GroupId { get; private set; }
    public DateTime AddedAt { get; private set; }

    [JsonIgnore]
    public string? AddedBy { get; private set; }

    [JsonIgnore]
    public GhaylUser? User { get; init; }

    [JsonIgnore]
    public Group? Group { get; init; }

    /// <summary>The membership command owns tenant, group eligibility and duplicate checks.</summary>
    public static UserGroup Create(string userId, Guid groupId, string? addedBy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return new UserGroup(userId, groupId, DateTime.UtcNow, addedBy);
    }
}
