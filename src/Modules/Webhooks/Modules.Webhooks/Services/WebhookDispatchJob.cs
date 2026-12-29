using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using Hangfire;
using Hangfire.Server;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Webhooks.Services;

public sealed class WebhookDeliveryFailedException : Exception
{
    public WebhookDeliveryFailedException() { }
    public WebhookDeliveryFailedException(string message) : base(message) { }
    public WebhookDeliveryFailedException(string message, Exception innerException) : base(message, innerException) { }
}

public sealed class WebhookDispatchJob(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    IWebhookSecretProtector secretProtector,
    ILogger<WebhookDispatchJob> logger)
{
    [AutomaticRetry(Attempts = 4, DelaysInSeconds = new[] { 30, 120, 600, 3600 }, OnAttemptsExceeded = AttemptsExceededAction.Fail)]
    public Task DispatchAsync(
        Guid subscriptionId,
        string tenantId,
        string eventType,
        string payloadJson,
        PerformContext? context,
        CancellationToken cancellationToken)
    {
        WebhookDispatcher.Validate(tenantId, eventType, payloadJson);
        cancellationToken.ThrowIfCancellationRequested();
        var attempt = checked(1 + (context?.GetJobParameter<int>("RetryCount") ?? 0));
        return WebhookTenantScope.RunAsync(scopeFactory, tenantId, DeliverAsync, cancellationToken);

        async Task DeliverAsync(WebhookDbContext db, CancellationToken ct)
        {
            var target = await db.Subscriptions.AsNoTracking()
                .Where(subscription => subscription.Id == subscriptionId && subscription.IsActive)
                .Select(subscription => new { subscription.Url, subscription.ProtectedSecret })
                .SingleOrDefaultAsync(ct)
                .ConfigureAwait(false);
            if (target is null)
            {
                return;
            }

            var secret = PersistedWebhookSecrets.Read(secretProtector, target.ProtectedSecret);
            var delivery = WebhookDelivery.Create(subscriptionId, eventType, payloadJson, attempt);
            await WebhookDeliveryService.SendAndRecordAsync(
                delivery, target.Url, secret, httpClientFactory, db, logger, ct).ConfigureAwait(false);

            if (delivery.HttpStatusCode is 0 or 408 or 429 or >= 500)
            {
                throw new WebhookDeliveryFailedException(
                    $"Delivery {delivery.Id:D} failed with status {delivery.HttpStatusCode}.");
            }
        }
    }
}

internal static class WebhookTenantScope
{
    internal static async Task RunAsync(
        IServiceScopeFactory factory,
        string tenantId,
        Func<WebhookDbContext, CancellationToken, Task> action,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var lookup = factory.CreateAsyncScope();
        await using var lookupLifetime = lookup.ConfigureAwait(false);
        var services = lookup.ServiceProvider;
        var store = services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        var tenant = await store.GetAsync(tenantId).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (tenant is null || !string.Equals(tenant.Id, tenantId, StringComparison.Ordinal))
        {
            return;
        }

        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetService<IMultiTenantContextSetter>() ?? accessor as IMultiTenantContextSetter
            ?? throw new InvalidOperationException("A webhook job requires an ambient tenant context setter.");
        var previous = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            // Create a new scope after resolution. Options and connections may be bound when first resolved.
            var execution = factory.CreateAsyncScope();
            await using var executionLifetime = execution.ConfigureAwait(false);
            var db = execution.ServiceProvider.GetRequiredService<WebhookDbContext>();
            if (!string.Equals(db.TenantInfo?.Id, tenantId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The webhook database is outside the requested tenant scope.");
            }

            await action(db, ct).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }
}
