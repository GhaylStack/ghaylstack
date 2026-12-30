using System.Text.Json.Serialization;

namespace GhaylStack.Modules.Identity.Domain;

public class GroupRole
{
    private GroupRole(Guid groupId, string roleId)
    {
        GroupId = groupId;
        RoleId = roleId;
    }

    public Guid GroupId { get; private set; }
    public string RoleId { get; private set; }

    [JsonIgnore]
    public Group? Group { get; init; }

    [JsonIgnore]
    public GhaylRole? Role { get; init; }

    /// <summary>Both keys must have been resolved in the same authorized tenant.</summary>
    public static GroupRole Create(Guid groupId, string roleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(roleId);
        return new GroupRole(groupId, roleId);
    }
}
