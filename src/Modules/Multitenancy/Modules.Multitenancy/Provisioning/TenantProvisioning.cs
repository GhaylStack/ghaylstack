using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Modules.Multitenancy.Provisioning;

/// <summary>History of one provisioning operation. The job owner decides when to retry.</summary>
[SuppressMessage("Naming", "CA1724", Justification = "Public callers depend on both this entity name and the versioned TenantProvisioning request namespace.")]
public sealed class TenantProvisioning(string tenantId, string correlationId)
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string TenantId { get; private set; } = tenantId;
    public string CorrelationId { get; private set; } = correlationId;
    public string? JobId { get; private set; }
    public TenantProvisioningStatus Status { get; private set; } = TenantProvisioningStatus.Pending;
    public string? CurrentStep { get; private set; }
    public string? Error { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }
    public ICollection<TenantProvisioningStep> Steps { get; private set; } = [];

    public void SetJobId(string jobId) => JobId = jobId;

    public void MarkRunning(string step)
    {
        StartedUtc ??= DateTime.UtcNow;
        CurrentStep = step;
        Status = TenantProvisioningStatus.Running;
    }

    public void MarkCompleted() => Finish(TenantProvisioningStatus.Completed, null, null);

    public void MarkFailed(string step, string error) => Finish(TenantProvisioningStatus.Failed, step, error);

    private void Finish(TenantProvisioningStatus outcome, string? step, string? error)
    {
        CompletedUtc = DateTime.UtcNow;
        CurrentStep = step;
        Error = error;
        Status = outcome;
    }
}
