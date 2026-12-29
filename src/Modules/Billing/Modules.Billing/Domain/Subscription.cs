using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class Subscription : BaseEntity<Guid>
{
    private Subscription() { }

    public string TenantId { get; private set; } = null!;
    public Guid PlanId { get; private set; }
    public DateTime StartUtc { get; private set; }
    public DateTime? EndUtc { get; private set; }
    public SubscriptionStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }

    public static Subscription Create(string tenantId, Guid planId, DateTime startUtc) =>
        Create(tenantId, planId, startUtc, null);

    public static Subscription Create(string tenantId, Guid planId, DateTime startUtc, DateTime? endUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentOutOfRangeException.ThrowIfEqual(planId, Guid.Empty);
        return new Subscription
        {
            Id = Guid.CreateVersion7(),
            TenantId = tenantId,
            PlanId = planId,
            StartUtc = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc),
            EndUtc = endUtc is { } end ? DateTime.SpecifyKind(end, DateTimeKind.Utc) : null,
            Status = SubscriptionStatus.Active,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public void Suspend() => ChangeStatus(SubscriptionStatus.Suspended);

    public void Reactivate() => ChangeStatus(SubscriptionStatus.Active);

    public void Cancel(DateTime endUtc)
    {
        EndUtc = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc);
        ChangeStatus(SubscriptionStatus.Cancelled);
    }

    public void Extend(DateTime endUtc)
    {
        if (EndUtc is { } current && endUtc <= current)
        {
            return;
        }

        EndUtc = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    private void ChangeStatus(SubscriptionStatus status)
    {
        Status = status;
        UpdatedAtUtc = DateTime.UtcNow;
    }
}
