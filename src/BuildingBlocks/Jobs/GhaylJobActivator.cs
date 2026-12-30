using System.Globalization;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using Hangfire;
using Hangfire.Server;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Jobs;

public class GhaylJobActivator(IServiceScopeFactory scopeFactory) : JobActivator
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));

    public override JobActivatorScope BeginScope(PerformContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.CancellationToken.ThrowIfCancellationRequested();
        var tenantId = ReadIdentity(context, "tenant");
        var actor = ReadIdentity(context, "userId");
        var run = new RunScope(_scopeFactory.CreateScope(), context);
        try
        {
            run.RestoreIdentity(tenantId, actor);
            return run;
        }
        catch
        {
            run.Dispose();
            throw;
        }
    }

    // Read only identity fields. Older producers stored an entire tenant descriptor.
    private static string? ReadIdentity(PerformContext run, string key)
    {
        var stored = run.Connection.GetJobParameter(run.BackgroundJob.Id, key);
        if (stored is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(stored);
            var value = document.RootElement;
            if (value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind == JsonValueKind.Object && key == "tenant")
            {
                value = ReadLegacyId(value);
            }

            if (value.ValueKind == JsonValueKind.String && value.GetString() is { } id &&
                !string.IsNullOrWhiteSpace(id) && !id.Any(char.IsControl))
            {
                return id;
            }
        }
        catch (JsonException)
        {
            // A parse error may quote private fields from a legacy job.
            throw InvalidIdentity();
        }

        throw InvalidIdentity();
    }

    private static JsonElement ReadLegacyId(JsonElement descriptor)
    {
        JsonElement result = default;
        foreach (var field in descriptor.EnumerateObject())
        {
            if (!field.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (result.ValueKind != JsonValueKind.Undefined)
            {
                throw InvalidIdentity();
            }

            result = field.Value;
        }

        return result;
    }

    private static InvalidOperationException InvalidIdentity() =>
        new(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
            ? "تعذّر التحقق من هوية المهمة."
            : "The job identity could not be verified.");

    private sealed class RunScope(IServiceScope scope, PerformContext run)
        : JobActivatorScope, IServiceProvider, IServiceProviderIsService
    {
        private readonly Stack<object> _owned = new();
        private IMultiTenantContextSetter? _setter;
        private IMultiTenantContext? _previous;
        private int _disposed;

        public void RestoreIdentity(string? tenantId, string? actor)
        {
            var provider = scope.ServiceProvider;
            var accessor = provider.GetService<IMultiTenantContextAccessor<AppTenantInfo>>();
            var setter = provider.GetService<IMultiTenantContextSetter>();
            if (setter is not null)
            {
                _previous = accessor?.MultiTenantContext ?? throw InvalidIdentity();
                _setter = setter;
                setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(null);
            }

            if ((tenantId is not null && setter is null) || accessor?.MultiTenantContext.TenantInfo is not null)
            {
                throw InvalidIdentity();
            }

            if (tenantId is not null)
            {
                BindTenant(tenantId, setter!, accessor!);
            }

            if (actor is not null)
            {
                provider.GetRequiredService<ICurrentUserInitializer>().SetCurrentUserId(actor);
            }
        }

        private void BindTenant(
            string id,
            IMultiTenantContextSetter setter,
            IMultiTenantContextAccessor<AppTenantInfo> accessor)
        {
            var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            // Hangfire exposes synchronous scope creation. The store has an async-only API.
            var tenant = store.GetAsync(id).GetAwaiter().GetResult();
            run.CancellationToken.ThrowIfCancellationRequested();
            if (tenant is null || !tenant.IsActive || tenant.ValidUpto <= DateTime.UtcNow ||
                !string.Equals(tenant.Id, id, StringComparison.Ordinal))
            {
                throw InvalidIdentity();
            }

            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            if (!ReferenceEquals(accessor.MultiTenantContext.TenantInfo, tenant))
            {
                throw InvalidIdentity();
            }
        }

        bool IServiceProviderIsService.IsService(Type serviceType) =>
            serviceType == typeof(PerformContext) ||
            scope.ServiceProvider.GetService<IServiceProviderIsService>()?.IsService(serviceType) == true;

        object? IServiceProvider.GetService(Type serviceType)
        {
            if (serviceType == typeof(PerformContext))
            {
                return run;
            }

            return serviceType == typeof(IServiceProviderIsService) ? this : scope.ServiceProvider.GetService(serviceType);
        }

        public override object Resolve(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            try
            {
                var registered = ((IServiceProvider)this).GetService(type);
                if (registered is not null)
                {
                    return registered;
                }

                var job = ActivatorUtilities.CreateInstance(this, type);
                if (job is IDisposable or IAsyncDisposable)
                {
                    _owned.Push(job);
                }

                return job;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public override void DisposeScope()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                ReleaseOwnedServices();
            }
            finally
            {
                if (_setter is not null && _previous is not null)
                {
                    _setter.MultiTenantContext = _previous;
                }
            }
        }

        private void ReleaseOwnedServices()
        {
            List<Exception>? errors = null;
            while (_owned.TryPop(out var job))
            {
                try
                {
                    Release(job);
                }
                catch (Exception failure) when (failure is not OutOfMemoryException)
                {
                    (errors ??= []).Add(failure);
                }
            }

            Release(scope);
            if (errors is not null)
            {
                throw new AggregateException(errors);
            }
        }

        private static void Release(object item)
        {
            if (item is IAsyncDisposable asynchronous)
            {
                asynchronous.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
            else if (item is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
