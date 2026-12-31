#nullable enable

using System;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class Subscription : BaseEntity<Guid>
{
    private Subscription() { }

    private Subscription(Assignment assignment, Term opening)
    {
        Id = Guid.CreateVersion7();
        (TenantId, PlanId, StartUtc) = assignment;
        (Status, EndUtc) = opening;
        CreatedAtUtc = DateTime.UtcNow;
    }

    public string TenantId { get; private set; } = null!;
    public Guid PlanId { get; private set; }
    public DateTime StartUtc { get; private set; }
    public DateTime? EndUtc { get; private set; }
    public SubscriptionStatus Status { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }

    public static Subscription Create(string tenantId, Guid planId, DateTime startUtc) =>
        Create(tenantId, planId, startUtc, null);

    public static Subscription Create(string tenantId, Guid planId, DateTime startUtc, DateTime? endUtc) =>
        new(Assign(tenantId, planId, startUtc), Term.From(SubscriptionStatus.Active, endUtc));

    public void Suspend() => Revise(Current with { Status = SubscriptionStatus.Suspended });

    public void Reactivate() => Revise(Current with { Status = SubscriptionStatus.Active });

    public void Cancel(DateTime endUtc) => Revise(Term.From(SubscriptionStatus.Cancelled, endUtc));

    public void Extend(DateTime endUtc) => Revise(Current.ExtendTo(endUtc));

    private readonly record struct Assignment(string TenantId, Guid PlanId, DateTime StartUtc);

    private static Assignment Assign(string tenantId, Guid planId, DateTime startUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentOutOfRangeException.ThrowIfEqual(planId, Guid.Empty);
        return new Assignment(tenantId, planId, MarkUtc(startUtc));
    }

    private readonly record struct Term(SubscriptionStatus Status, DateTime? EndUtc)
    {
        public static Term From(SubscriptionStatus status, DateTime? endUtc) =>
            new(status, endUtc is DateTime end ? MarkUtc(end) : null);

        public Term? ExtendTo(DateTime endUtc) =>
            EndUtc is DateTime current && endUtc.Ticks <= current.Ticks
                ? null
                : From(Status, endUtc);
    }

    private Term Current => new(Status, EndUtc);

    private void Revise(Term? proposal)
    {
        // An unchanged status can be a real revision. Only a declined extension has no proposal.
        if (proposal is Term accepted)
        {
            (Status, EndUtc) = accepted;
            UpdatedAtUtc = DateTime.UtcNow;
        }
    }

    private static DateTime MarkUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
