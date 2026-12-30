using System.ComponentModel.DataAnnotations.Schema;

namespace GhaylStack.Modules.Multitenancy.Provisioning;

public sealed class TenantProvisioningStep(Guid provisioningId, TenantProvisioningStepName step)
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid ProvisioningId { get; private set; } = provisioningId;

    [ForeignKey(nameof(ProvisioningId))]
    public TenantProvisioning? Provisioning { get; private set; }

    public TenantProvisioningStepName Step { get; private set; } = step;
    public TenantProvisioningStatus Status { get; private set; } = TenantProvisioningStatus.Pending;
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }

    /// <summary>Historical diagnostics for the job owner. A retry can succeed after a failure.</summary>
    public string? Error { get; private set; }

    public void MarkRunning()
    {
        StartedUtc ??= DateTime.UtcNow;
        Status = TenantProvisioningStatus.Running;
    }

    public void MarkCompleted() => Finish(TenantProvisioningStatus.Completed);

    public void MarkFailed(string error)
    {
        Error = error;
        Finish(TenantProvisioningStatus.Failed);
    }

    private void Finish(TenantProvisioningStatus outcome)
    {
        CompletedUtc = DateTime.UtcNow;
        Status = outcome;
    }
}
