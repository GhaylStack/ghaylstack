using System;
using System.Collections.Generic;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Identity.Domain;

public class Group : IAuditableEntity, ISoftDeletable
{
    private Group()
    {
    }

    public Guid Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public bool IsDefault { get; private set; }
    public bool IsSystemGroup { get; private set; }

    public DateTimeOffset CreatedOnUtc { get; private set; }
    public string? CreatedBy { get; private set; }
    public DateTimeOffset? LastModifiedOnUtc { get; private set; }
    public string? LastModifiedBy { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public virtual ICollection<GroupRole> GroupRoles { get; private set; } = [];
    public virtual ICollection<UserGroup> UserGroups { get; private set; } = [];

    public static Group Create(
        string name,
        string? description = null,
        bool isDefault = false,
        bool isSystemGroup = false,
        string? createdBy = null)
    {
        var group = new Group
        {
            Id = Guid.NewGuid(),
            IsDefault = isDefault,
            IsSystemGroup = isSystemGroup
        };

        group.SetDetails(name, description);
        (group.CreatedOnUtc, group.CreatedBy) = Stamp(createdBy);
        return group;
    }

    public void Update(string name, string? description, string? modifiedBy = null)
    {
        SetDetails(name, description);
        RecordModification(modifiedBy);
    }

    public void SetAsDefault(bool isDefault, string? modifiedBy = null)
    {
        IsDefault = isDefault;
        RecordModification(modifiedBy);
    }

    public void Delete(string? deletedBy = null)
    {
        IsDeleted = true;
        (DeletedOnUtc, DeletedBy) = Stamp(deletedBy);
    }

    private void SetDetails(string name, string? description)
    {
        Name = name;
        Description = description;
    }

    private void RecordModification(string? actor) =>
        (LastModifiedOnUtc, LastModifiedBy) = Stamp(actor);

    private static (DateTimeOffset AtUtc, string? Actor) Stamp(string? actor) =>
        (TimeProvider.System.GetUtcNow(), actor);
}
