using Hangfire;
using Hangfire.Logging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GhaylStack.Framework.Jobs;

internal sealed class HangfireHostRegistration : IDisposable
{
    private static readonly Lock Gate = new();
    private static HangfireHostRegistration? active;
    private JobActivator? previous;
    private JobActivator? installed;
    private object[] filters = [];

    internal static void Register(IServiceCollection services, Action<IServiceProvider, IGlobalConfiguration> storage)
    {
        services.AddSingleton(static _ => new HangfireHostRegistration());
        services.AddSingleton<GhaylJobActivator>();
        services.TryAddSingleton<JobActivator>(static provider => provider.GetRequiredService<GhaylJobActivator>());

        // Hangfire sets the process-wide activator before configuring storage. Protect
        // that library factory too, so a rejected host cannot redirect another host's jobs.
        var first = services.Count;
        services.AddHangfire(storage);
        var registration = services.Skip(first).SingleOrDefault(static d => d.ServiceType == typeof(IGlobalConfiguration));
        if (registration?.ImplementationFactory is { } factory)
        {
            services[services.IndexOf(registration)] = ServiceDescriptor.Singleton<IGlobalConfiguration>(
                provider => Initialize(provider, factory));
        }
    }

    private static IGlobalConfiguration Initialize(IServiceProvider provider, Func<IServiceProvider, object> factory)
    {
        lock (Gate)
        {
            if (active is not null)
            {
                throw new InvalidOperationException("A Hangfire scheduler is already active in this process.");
            }

            var scheduler = provider.GetRequiredService<HangfireHostRegistration>();
            scheduler.previous = JobActivator.Current;
            try
            {
                var hangfire = (IGlobalConfiguration)factory(provider);
                scheduler.installed = provider.GetRequiredService<GhaylJobActivator>();
                hangfire.UseActivator(scheduler.installed);
                scheduler.filters = [new GhaylJobFilter(provider), new LogJobFilter(), new HangfireTelemetryFilter()];
                foreach (var filter in scheduler.filters)
                {
                    GlobalJobFilters.Filters.Add(filter);
                }

                active = scheduler;
                return hangfire;
            }
            catch
            {
                scheduler.Detach();
                JobActivator.Current = scheduler.previous;
                throw;
            }
        }
    }

    public void Dispose() => Release(this);

    private static void Release(HangfireHostRegistration scheduler)
    {
        lock (Gate)
        {
            if (active != scheduler)
            {
                return;
            }

            scheduler.Detach();
            if (scheduler.previous is { } original && ReferenceEquals(JobActivator.Current, scheduler.installed))
            {
                JobActivator.Current = original;
            }

            active = null;
        }
    }

    private void Detach()
    {
        // The built-in provider retains the host logger factory, which DI is about to dispose.
        LogProvider.SetCurrentLogProvider(null);
        foreach (var filter in filters)
        {
            GlobalJobFilters.Filters.Remove(filter);
        }

        filters = [];
    }
}
