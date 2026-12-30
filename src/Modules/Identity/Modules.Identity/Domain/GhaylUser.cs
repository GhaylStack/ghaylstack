using System.ComponentModel.DataAnnotations.Schema;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Identity.Domain.Events;
using Microsoft.AspNetCore.Identity;

namespace GhaylStack.Modules.Identity.Domain;

/// <summary>Persistence model. Project to an authorized response before leaving the service.</summary>
[GhaylStack.Framework.Core.StoredName("GhaylUser")]
public class GhaylUser : IdentityUser, IHasDomainEvents
{
    private readonly List<IDomainEvent> _pending = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public string? FirstName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public string? LastName { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public Uri? ImageUrl { get; set; }

    public bool IsActive { get; set; }
    public string? Locale { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public string? ObjectId { get; set; }

    // Historical columns only. Session ownership and rotation are enforced by the session service.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public string? RefreshToken { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    public DateTime RefreshTokenExpiryTime { get; set; }

    public DateTime LastPasswordChangeDate { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    [SuppressMessage("Usage", "CA2227", Justification = "The public account contract allows callers to replace the history collection.")]
    public virtual ICollection<PasswordHistory> PasswordHistories { get; set; } = new List<PasswordHistory>();

    [NotMapped, JsonIgnore]
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _pending.AsReadOnly();

    public void ClearDomainEvents() => _pending.Clear();

    public void RecordRegistered(string? tenantId = null) =>
        _pending.Add(UserRegisteredEvent.Create(Id, Email ?? string.Empty, FirstName, LastName, tenantId: tenantId));

    public void RecordPasswordChanged(bool wasReset = false, string? tenantId = null) =>
        _pending.Add(PasswordChangedEvent.Create(Id, wasReset, tenantId: tenantId));

    public void Activate(string? activatedBy = null, string? tenantId = null)
    {
        if (IsActive)
        {
            return;
        }

        _pending.Add(UserActivatedEvent.Create(Id, activatedBy, tenantId: tenantId));
        IsActive = true;
    }

    public void Deactivate(string? deactivatedBy = null, string? reason = null, string? tenantId = null)
    {
        if (!IsActive)
        {
            return;
        }

        _pending.Add(UserDeactivatedEvent.Create(Id, deactivatedBy, reason, tenantId: tenantId));
        IsActive = false;
    }

    public void RecordRolesAssigned(IEnumerable<string> assignedRoles, string? tenantId = null)
    {
        ArgumentNullException.ThrowIfNull(assignedRoles);
        var selection = assignedRoles.ToArray();
        if (selection.Length > 0)
        {
            _pending.Add(UserRoleAssignedEvent.Create(Id, Array.AsReadOnly(selection), tenantId: tenantId));
        }
    }
}
