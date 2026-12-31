#nullable enable

using System;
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
            StartUtc = MarkUtc(startUtc),
            EndUtc = endUtc is DateTime end ? MarkUtc(end) : null,
            Status = SubscriptionStatus.Active,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public void Suspend() => ReviseTerm(SubscriptionStatus.Suspended, EndUtc);

    public void Reactivate() => ReviseTerm(SubscriptionStatus.Active, EndUtc);

    public void Cancel(DateTime endUtc) => ReviseTerm(SubscriptionStatus.Cancelled, MarkUtc(endUtc));

    public void Extend(DateTime endUtc)
    {
        if (EndUtc is DateTime current && endUtc.Ticks <= current.Ticks)
        {
            return;
        }

        ReviseTerm(Status, MarkUtc(endUtc));
    }

    private void ReviseTerm(SubscriptionStatus status, DateTime? endUtc)
    {
        Status = status;
        EndUtc = endUtc;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    private static DateTime MarkUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
