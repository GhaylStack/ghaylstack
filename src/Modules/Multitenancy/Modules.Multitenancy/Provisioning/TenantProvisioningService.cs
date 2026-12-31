using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Reservations =
        new(StringComparer.Ordinal);

    public Task<TenantProvisioning> StartAsync(string tenantId, CancellationToken cancellationToken) =>
        StartCoreAsync(tenantId, null, cancellationToken);

    public async Task<string> RetryAsync(string tenantId, CancellationToken cancellationToken)
    {
        var attempt = await StartAsync(tenantId, cancellationToken).ConfigureAwait(false);
        return attempt.CorrelationId;
    }

    internal async Task<TenantProvisioning> StartCoreAsync(
        string tenantId,
        TenantInitialPasswordBuffer.Enrollment? enrollment,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = await tenantStore.GetAsync(tenantId).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (tenant?.Id is not string owner || !string.Equals(owner, tenantId, StringComparison.Ordinal))
        {
            throw new NotFoundException().Localized<MultitenancyResources>(
                "Multitenancy.TenantNotFoundForProvisioning", tenantId);
        }

        if (dbContext.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null)
        {
            throw new InvalidOperationException("Provisioning must start outside an existing catalog transaction.");
        }

        var dispatch = SelectDispatch();
        var attempt = await ReserveAsync(owner, dispatch, enrollment, cancellationToken).ConfigureAwait(false);
        try
        {
            await dispatch.ExecuteAsync(attempt, cancellationToken).ConfigureAwait(false);
            return attempt;
        }
        finally
        {
            Detach(attempt);
        }
    }

    private Dispatch SelectDispatch()
    {
        // Only the storage lookup can select the inline path. The choice holds
        // through reservation retries and any subsequent dispatch failure.
        try
        {
            _ = JobStorage.Current;
        }
        catch (InvalidOperationException)
        {
            return new InlineDispatch(scopeFactory, logger);
        }

        return new QueueDispatch(jobService, dbContext);
    }

    private async Task<TenantProvisioning> ReserveAsync(
        string tenantId,
        Dispatch dispatch,
        TenantInitialPasswordBuffer.Enrollment? enrollment,
        CancellationToken cancellationToken)
    {
        // Only the caller that installed its signal can remove it. A waiting caller
        // cancels its own wait without affecting the owner or any other waiter.
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var owner = Reservations.GetOrAdd(tenantId, signal);
            if (ReferenceEquals(owner, signal))
            {
                break;
            }

            await owner.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attempt = dispatch.CreateAttempt(tenantId);
            try
            {
                await PersistAsync(attempt, enrollment, cancellationToken).ConfigureAwait(false);
                return attempt;
            }
            catch
            {
                Detach(attempt);
                throw;
            }
        }
        finally
        {
            Reservations.TryRemove(tenantId, out _);
            signal.SetResult();
        }
    }

    private async Task PersistAsync(
        TenantProvisioning attempt,
        TenantInitialPasswordBuffer.Enrollment? enrollment,
        CancellationToken cancellationToken)
    {
        if (dbContext.Database.IsRelational())
        {
            // Once an operation returns to EF, even a later retry failure can leave
            // the outcome of a previous commit unknown.
            var commitPossible = false;
            try
            {
                var strategy = dbContext.Database.CreateExecutionStrategy();
                await strategy.ExecuteInTransactionAsync(
                    attempt,
                    async (row, token) =>
                    {
                        var count = await InsertAsync(row, token).ConfigureAwait(false);
                        token.ThrowIfCancellationRequested();
                        commitPossible = true;
                        return count;
                    },
                    ExistsAsync,
                    IsolationLevel.Serializable,
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                if (commitPossible && enrollment is { } pending && await MayExistAsync(attempt).ConfigureAwait(false))
                {
                    pending.Accept();
                }

                throw;
            }
        }
        else
        {
            await InsertAsync(attempt, cancellationToken).ConfigureAwait(false);
        }

        enrollment?.Accept();
        dbContext.ChangeTracker.AcceptAllChanges();
    }

    private async Task<int> InsertAsync(TenantProvisioning attempt, CancellationToken cancellationToken)
    {
        var latest = await LatestStatusAsync(attempt.TenantId, cancellationToken).ConfigureAwait(false);
        if (latest is TenantProvisioningStatus.Pending or TenantProvisioningStatus.Running)
        {
            throw new CustomException().Localized<MultitenancyResources>(
                "Multitenancy.ProvisioningAlreadyRunning", attempt.TenantId);
        }

        dbContext.TenantProvisionings.Add(attempt);
        return await dbContext.SaveChangesAsync(
            acceptAllChangesOnSuccess: false, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private Task<bool> ExistsAsync(TenantProvisioning attempt, CancellationToken cancellationToken) =>
        dbContext.TenantProvisionings.AsNoTracking().AnyAsync(
            row => row.Id == attempt.Id
                && row.TenantId == attempt.TenantId
                && row.CorrelationId == attempt.CorrelationId,
            cancellationToken);

    private async Task<bool> MayExistAsync(TenantProvisioning attempt)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return await ExistsAsync(attempt, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Preserve both the original transaction error and the potential worker's handoff.
            return true;
        }
    }

    private void Detach(TenantProvisioning attempt)
    {
        foreach (var step in attempt.Steps.ToArray())
        {
            dbContext.Entry(step).State = EntityState.Detached;
        }

        dbContext.Entry(attempt).State = EntityState.Detached;
    }

    private abstract class Dispatch
    {
        public virtual TenantProvisioning CreateAttempt(string tenantId)
        {
            var attempt = new TenantProvisioning(tenantId, Guid.NewGuid().ToString("D"));
            foreach (var step in Enum.GetValues<TenantProvisioningStepName>())
            {
                attempt.Steps.Add(new TenantProvisioningStep(attempt.Id, step));
            }

            return attempt;
        }

        public abstract Task ExecuteAsync(TenantProvisioning attempt, CancellationToken cancellationToken);
    }

    private sealed class QueueDispatch(IJobService jobs, TenantDbContext catalog) : Dispatch
    {
        public override async Task ExecuteAsync(TenantProvisioning attempt, CancellationToken cancellationToken)
        {
            var tenantId = attempt.TenantId;
            var correlationId = attempt.CorrelationId;
            cancellationToken.ThrowIfCancellationRequested();
            var jobId = jobs.Enqueue<TenantProvisioningJob>(
                job => job.RunAsync(tenantId, correlationId, CancellationToken.None));
            attempt.SetJobId(jobId);
            await catalog.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class InlineDispatch(IServiceScopeFactory scopes, ILogger log) : Dispatch
    {
        public override TenantProvisioning CreateAttempt(string tenantId)
        {
            var attempt = base.CreateAttempt(tenantId);
            attempt.SetJobId("inline");
            return attempt;
        }

        public override async Task ExecuteAsync(TenantProvisioning attempt, CancellationToken cancellationToken)
        {
            InlineProvisioning(log, attempt.TenantId, attempt.CorrelationId);
            await using var scope = scopes.CreateAsyncScope();
            var worker = scope.ServiceProvider.GetRequiredService<TenantProvisioningJob>();
            await worker.RunAsync(attempt.TenantId, attempt.CorrelationId, cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(
        EventId = 12005,
        EventName = "InlineProvisioning",
        Level = LogLevel.Warning,
        Message = "No job storage configured. Running provisioning for tenant {TenantId} and correlation {CorrelationId} inline.")]
    private static partial void InlineProvisioning(ILogger logger, string tenantId, string correlationId);

    private IOrderedQueryable<TenantProvisioning> History(string tenantId) =>
        dbContext.TenantProvisionings
            .AsNoTracking()
            .Where(row => row.TenantId == tenantId)
            .OrderByDescending(row => row.CreatedUtc);

    private Task<TenantProvisioningStatus?> LatestStatusAsync(string tenantId, CancellationToken cancellationToken) =>
        History(tenantId)
            .Select(row => (TenantProvisioningStatus?)row.Status)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<TenantProvisioning?> GetLatestAsync(string tenantId, CancellationToken cancellationToken) =>
        History(tenantId)
            .Include(row => row.Steps.OrderBy(item => item.Step))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<TenantProvisioningStatusDto> GetStatusAsync(string tenantId, CancellationToken cancellationToken)
    {
        var attempt = await GetLatestAsync(tenantId, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException().Localized<MultitenancyResources>(
                "Multitenancy.ProvisioningNotFound", tenantId);

        var steps = attempt.Steps
            .OrderBy(item => item.Step)
            .Select(item => new TenantProvisioningStepDto(
                item.Step.ToString(),
                item.Status.ToString(),
                Utc(item.StartedUtc),
                Utc(item.CompletedUtc),
                Filter(item.Error)))
            .ToArray();
        return new TenantProvisioningStatusDto(
            attempt.TenantId,
            attempt.Status.ToString(),
            attempt.CorrelationId,
            attempt.CurrentStep,
            Filter(attempt.Error),
            DateTime.SpecifyKind(attempt.CreatedUtc, DateTimeKind.Utc),
            Utc(attempt.StartedUtc),
            Utc(attempt.CompletedUtc),
            steps);
    }

    private static DateTime? Utc(DateTime? value) =>
        value is DateTime timestamp ? DateTime.SpecifyKind(timestamp, DateTimeKind.Utc) : null;

    public async Task EnsureCanActivateAsync(string tenantId, CancellationToken cancellationToken)
    {
        var latest = await LatestStatusAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (latest is null or TenantProvisioningStatus.Completed)
        {
            return;
        }

        var state = latest.Value.ToString();
        throw new CustomException($"Activation denied for tenant {tenantId} while provisioning is {state}.")
            .Localized<MultitenancyResources>("Multitenancy.TenantNotProvisioned", tenantId, state);
    }

    public Task<bool> MarkRunningAsync(
        string tenantId,
        string correlationId,
        TenantProvisioningStepName step,
        CancellationToken cancellationToken) =>
        ApplyAsync(tenantId, correlationId, new Transition(TenantProvisioningStatus.Running, step), cancellationToken);

    public Task MarkStepCompletedAsync(
        string tenantId,
        string correlationId,
        TenantProvisioningStepName step,
        CancellationToken cancellationToken) =>
        ApplyAsync(tenantId, correlationId, new Transition(TenantProvisioningStatus.Completed, step), cancellationToken);

    public Task MarkFailedAsync(
        string tenantId,
        string correlationId,
        TenantProvisioningStepName step,
        string error,
        CancellationToken cancellationToken)
    {
        var detail = Filter(error) ?? string.Empty;
        var failure = new Transition(TenantProvisioningStatus.Failed, step, detail);
        return ApplyAsync(tenantId, correlationId, failure, cancellationToken);
    }

    public Task MarkCompletedAsync(string tenantId, string correlationId, CancellationToken cancellationToken) =>
        ApplyAsync(tenantId, correlationId, new Transition(TenantProvisioningStatus.Completed), cancellationToken);

    private async Task<bool> ApplyAsync(
        string tenantId,
        string correlationId,
        Transition transition,
        CancellationToken cancellationToken)
    {
        var attempt = await dbContext.TenantProvisionings
            .AsTracking()
            .Include(row => row.Steps)
            .SingleOrDefaultAsync(
                row => row.TenantId == tenantId && row.CorrelationId == correlationId,
                cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException().Localized<MultitenancyResources>(
                "Multitenancy.ProvisioningCorrelationNotFound", correlationId, tenantId);

        if (!transition.Apply(attempt))
        {
            return false;
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private readonly record struct Transition(
        TenantProvisioningStatus Target,
        TenantProvisioningStepName? Step = null,
        string Detail = "")
    {
        // A false result suppresses the save, even if the context tracks unrelated changes.
        public bool Apply(TenantProvisioning attempt)
        {
            if (Step is not { } name)
            {
                if (attempt.Status == TenantProvisioningStatus.Completed)
                {
                    return false;
                }

                attempt.MarkCompleted();
                return true;
            }

            var checkpoint = attempt.Steps.SingleOrDefault(item => item.Step == name)
                ?? throw new InvalidOperationException("The provisioning attempt does not contain the requested step.");

            // An explicit failure can supersede an already completed checkpoint.
            if (Target == TenantProvisioningStatus.Failed)
            {
                checkpoint.MarkFailed(Detail);
                attempt.MarkFailed(name.ToString(), Detail);
                return true;
            }

            if (checkpoint.Status == TenantProvisioningStatus.Completed)
            {
                return false;
            }

            if (Target == TenantProvisioningStatus.Running)
            {
                attempt.MarkRunning(name.ToString());
                checkpoint.MarkRunning();
            }
            else
            {
                checkpoint.MarkCompleted();
            }

            return true;
        }
    }

    private static readonly SearchValues<string> SensitiveTerms = SearchValues.Create(
    [
        "password", "passwd", "passphrase", "pwd", "credential", "secret", "token", "authorization",
        "bearer ", "api key", "apikey", "api_key", "api-key", "private key", "access key", "accesskey",
        "connectionstring", "connection string", "connection_string", "connection-string", "connect to ",
        "connection uri", "host:", "server:", "user id:", "username:", "://", "-----BEGIN "
    ], StringComparison.OrdinalIgnoreCase);

    private static readonly SearchValues<string> AssignmentTerms = SearchValues.Create(
    [
        "host", "server", "user", "uid", "database", "port", "catalog", "data source", "datasource",
        "accountkey", "endpoint"
    ], StringComparison.OrdinalIgnoreCase);

    private static string? Filter(string? detail)
    {
        var text = detail.AsSpan();
        var sensitive = text.IndexOfAny(SensitiveTerms) >= 0
            || (text.Contains('=') && text.IndexOfAny(AssignmentTerms) >= 0);
        return sensitive ? "[redacted]" : detail;
    }
}
