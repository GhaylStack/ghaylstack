using System.Buffers;
using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Localization;
using GhaylStack.Modules.Multitenancy.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Multitenancy.Provisioning;

public sealed partial class TenantProvisioningService(
    TenantDbContext dbContext,
    IMultiTenantStore<AppTenantInfo> tenantStore,
    IJobService jobService,
    IServiceScopeFactory scopeFactory,
    ILogger<TenantProvisioningService> logger) : ITenantProvisioningService
{
    private static readonly ConcurrentDictionary<string, Task> Reservations = new(StringComparer.Ordinal);
    private static readonly SearchValues<string> SensitiveTerms = SearchValues.Create(
        ["password", "passwd", "passphrase", "pwd", "credential", "secret", "token", "authorization",
            "bearer ", "api key", "apikey", "api_key", "api-key", "private key", "access key", "accesskey",
            "connectionstring", "connection string", "connection_string", "connection-string", "connect to ",
            "connection uri", "host:", "server:", "user id:", "username:", "://", "-----BEGIN "],
        StringComparison.OrdinalIgnoreCase);
    private static readonly SearchValues<string> ConnectionFields = SearchValues.Create(
        ["host", "server", "user", "uid", "database", "port", "catalog", "data source", "datasource",
            "accountkey", "endpoint"], StringComparison.OrdinalIgnoreCase);

    public Task<TenantProvisioning> StartAsync(string tenantId, CancellationToken cancellationToken)
        => StartCoreAsync(tenantId, null, cancellationToken);

    internal async Task<TenantProvisioning> StartCoreAsync(string tenantId,
        TenantInitialPasswordBuffer.Enrollment? enrollment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = await tenantStore.GetAsync(tenantId).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (tenant is null || !string.Equals(tenant.Id, tenantId, StringComparison.Ordinal))
        {
            throw new NotFoundException().Localized<MultitenancyResources>(
                "Multitenancy.TenantNotFoundForProvisioning", tenantId);
        }

        // A worker in another scope must be able to read the complete attempt
        // as soon as the queue accepts it. Never dispatch from an outer transaction.
        if (dbContext.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException("Provisioning must start outside an existing catalog transaction.");
        }

        var inline = !HasJobStorage();
        var attempt = await ReserveAsync(tenant.Id, inline, enrollment, cancellationToken).ConfigureAwait(false);
        var correlation = attempt.CorrelationId;
        try
        {
            if (inline)
            {
                InlineProvisioning(logger, tenant.Id, correlation);
                var scope = scopeFactory.CreateAsyncScope();
                await using var lifetime = scope.ConfigureAwait(false);
                var job = scope.ServiceProvider.GetRequiredService<TenantProvisioningJob>();
                await job.RunAsync(tenant.Id, correlation, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                // Keep both the enqueue and the job-ID update outside the
                // reservation retry. An uncertain queue result must not run inline.
                cancellationToken.ThrowIfCancellationRequested();
                var id = tenant.Id;
                var jobId = jobService.Enqueue<TenantProvisioningJob>(
                    job => job.RunAsync(id, correlation, CancellationToken.None));
                attempt.SetJobId(jobId);
                await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return attempt;
        }
        finally
        {
            // Inline execution and a fast worker can both update another
            // context. Do not let a tracked Pending copy mask their results.
            Detach(attempt);
        }
    }

    public async Task<string> RetryAsync(string tenantId, CancellationToken cancellationToken)
    {
        var attempt = await StartAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return attempt.CorrelationId;
    }

    public Task<TenantProvisioning?> GetLatestAsync(string tenantId, CancellationToken cancellationToken)
        => Latest(tenantId).Include(attempt => attempt.Steps.OrderBy(step => step.Step))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<TenantProvisioningStatusDto> GetStatusAsync(string tenantId, CancellationToken cancellationToken)
    {
        var attempt = await GetLatestAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException().Localized<MultitenancyResources>(
                "Multitenancy.ProvisioningNotFound", tenantId);

        var steps = attempt.Steps.OrderBy(static s => s.Step)
            .Select(static s => new TenantProvisioningStepDto(s.Step.ToString(), s.Status.ToString(),
                Utc(s.StartedUtc), Utc(s.CompletedUtc), SafeDetail(s.Error)))
            .ToArray();
        return new TenantProvisioningStatusDto(attempt.TenantId, attempt.Status.ToString(), attempt.CorrelationId,
            attempt.CurrentStep, SafeDetail(attempt.Error), DateTime.SpecifyKind(attempt.CreatedUtc, DateTimeKind.Utc),
            Utc(attempt.StartedUtc), Utc(attempt.CompletedUtc), steps);
    }

    public async Task EnsureCanActivateAsync(string tenantId, CancellationToken cancellationToken)
    {
        var status = await LatestStatusAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (status is not null and not TenantProvisioningStatus.Completed)
        {
            string state = status.Value.ToString();
            throw new CustomException($"Activation denied for tenant {tenantId} while provisioning is {state}.")
                .Localized<MultitenancyResources>("Multitenancy.TenantNotProvisioned", tenantId, state);
        }
    }

    public async Task<bool> MarkRunningAsync(string tenantId, string correlationId, TenantProvisioningStepName step,
        CancellationToken cancellationToken)
    {
        var attempt = await FindAsync(tenantId, correlationId, cancellationToken).ConfigureAwait(false);
        var selected = RequireStep(attempt, step);
        if (selected.Status == TenantProvisioningStatus.Completed)
        {
            return false;
        }

        attempt.MarkRunning(step.ToString());
        selected.MarkRunning();
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task MarkStepCompletedAsync(string tenantId, string correlationId, TenantProvisioningStepName step,
        CancellationToken cancellationToken)
    {
        var attempt = await FindAsync(tenantId, correlationId, cancellationToken).ConfigureAwait(false);
        var selected = RequireStep(attempt, step);
        if (selected.Status != TenantProvisioningStatus.Completed)
        {
            selected.MarkCompleted();
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task MarkFailedAsync(string tenantId, string correlationId, TenantProvisioningStepName step,
        string error, CancellationToken cancellationToken)
    {
        var attempt = await FindAsync(tenantId, correlationId, cancellationToken).ConfigureAwait(false);
        var selected = RequireStep(attempt, step);
        var detail = SafeDetail(error) ?? string.Empty;
        selected.MarkFailed(detail);
        attempt.MarkFailed(step.ToString(), detail);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkCompletedAsync(string tenantId, string correlationId, CancellationToken cancellationToken)
    {
        var attempt = await FindAsync(tenantId, correlationId, cancellationToken).ConfigureAwait(false);
        if (attempt.Status != TenantProvisioningStatus.Completed)
        {
            attempt.MarkCompleted();
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private IQueryable<TenantProvisioning> Latest(string tenantId)
        => dbContext.TenantProvisionings.AsNoTracking().Where(p => p.TenantId == tenantId)
            .OrderByDescending(p => p.CreatedUtc);

    private Task<TenantProvisioningStatus?> LatestStatusAsync(string tenantId, CancellationToken ct)
        => Latest(tenantId).Select(p => (TenantProvisioningStatus?)p.Status).FirstOrDefaultAsync(ct);

    private async Task<TenantProvisioning> FindAsync(string tenantId, string correlationId, CancellationToken ct)
        => await dbContext.TenantProvisionings.Include(p => p.Steps)
            .SingleOrDefaultAsync(p => p.TenantId == tenantId && p.CorrelationId == correlationId, ct)
            .ConfigureAwait(false)
            ?? throw new NotFoundException().Localized<MultitenancyResources>(
                "Multitenancy.ProvisioningCorrelationNotFound", correlationId, tenantId);

    private static TenantProvisioningStep RequireStep(TenantProvisioning attempt, TenantProvisioningStepName step)
        => attempt.Steps.SingleOrDefault(s => s.Step == step)
            ?? throw new InvalidOperationException("The provisioning attempt does not contain the requested step.");

    private async Task<TenantProvisioning> ReserveAsync(string tenantId, bool inline,
        TenantInitialPasswordBuffer.Enrollment? enrollment, CancellationToken ct)
    {
        // Only serialize the short eligibility check and insert. The gate is
        // removed on every exit and never holds a per-tenant disposable object.
        var owner = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            var current = Reservations.GetOrAdd(tenantId, owner.Task);
            if (ReferenceEquals(current, owner.Task))
            {
                break;
            }

            await current.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            var attempt = new TenantProvisioning(tenantId, Guid.NewGuid().ToString("D"));
            foreach (var step in Enum.GetValues<TenantProvisioningStepName>())
            {
                attempt.Steps.Add(new TenantProvisioningStep(attempt.Id, step));
            }

            if (inline)
            {
                attempt.SetJobId("inline");
            }

            await InsertAsync(attempt, enrollment, ct).ConfigureAwait(false);
            return attempt;
        }
        finally
        {
            Reservations.TryRemove(tenantId, out _);
            owner.SetResult();
        }
    }

    private async Task InsertAsync(TenantProvisioning attempt, TenantInitialPasswordBuffer.Enrollment? enrollment,
        CancellationToken ct)
    {
        var commitPossible = false;
        try
        {
            if (dbContext.Database.IsRelational())
            {
                var strategy = dbContext.Database.CreateExecutionStrategy();
                await strategy.ExecuteInTransactionAsync(
                    async token =>
                    {
                        await CheckAndSaveAsync(attempt, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        commitPossible = true;
                    },
                    token => dbContext.TenantProvisionings.AsNoTracking().AnyAsync(
                        p => p.Id == attempt.Id && p.TenantId == attempt.TenantId &&
                            p.CorrelationId == attempt.CorrelationId, token),
                    IsolationLevel.Serializable, ct).ConfigureAwait(false);
            }
            else
            {
                await CheckAndSaveAsync(attempt, ct).ConfigureAwait(false);
            }

            // A reservation can be observed before dispatch or job ID storage.
            // Never revoke its handoff on a subsequent cancellation or fault.
            enrollment?.Accept();
            dbContext.ChangeTracker.AcceptAllChanges();
        }
        catch
        {
            if (commitPossible && enrollment is not null && await MayExistAsync(attempt).ConfigureAwait(false))
            {
                enrollment.Accept();
            }

            Detach(attempt);
            throw;
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types",
        Justification = "Failure to prove rollback must preserve the handoff and the original exception.")]
    private async Task<bool> MayExistAsync(TenantProvisioning attempt)
    {
        // A lost commit acknowledgement is different from a failed insert.
        // Use the unique attempt, independent of request cancellation.
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return await dbContext.TenantProvisionings.AsNoTracking().AnyAsync(
                p => p.Id == attempt.Id && p.TenantId == attempt.TenantId && p.CorrelationId == attempt.CorrelationId,
                timeout.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return true;
        }
    }

    private async Task CheckAndSaveAsync(TenantProvisioning attempt, CancellationToken ct)
    {
        var status = await LatestStatusAsync(attempt.TenantId, ct).ConfigureAwait(false);
        if (status is TenantProvisioningStatus.Pending or TenantProvisioningStatus.Running)
        {
            throw new CustomException().Localized<MultitenancyResources>(
                "Multitenancy.ProvisioningAlreadyRunning", attempt.TenantId);
        }

        dbContext.TenantProvisionings.Add(attempt);
        await dbContext.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct).ConfigureAwait(false);
    }

    private void Detach(TenantProvisioning attempt)
    {
        foreach (var step in attempt.Steps.ToArray())
        {
            dbContext.Entry(step).State = EntityState.Detached;
        }

        dbContext.Entry(attempt).State = EntityState.Detached;
    }

    private static bool HasJobStorage()
    {
        try
        {
            _ = JobStorage.Current;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static DateTime? Utc(DateTime? time)
        => time.HasValue ? DateTime.SpecifyKind(time.Value, DateTimeKind.Utc) : null;

    private static string? SafeDetail(string? error)
    {
        if (string.IsNullOrEmpty(error))
        {
            return error;
        }

        var text = error.AsSpan();
        return text.ContainsAny(SensitiveTerms) || (text.Contains('=') && text.ContainsAny(ConnectionFields))
            ? "[redacted]"
            : error;
    }

    [LoggerMessage(12005, LogLevel.Warning,
        "No job storage configured. Running provisioning for tenant {TenantId} and correlation {CorrelationId} inline.")]
    private static partial void InlineProvisioning(ILogger logger, string tenantId, string correlationId);
}
