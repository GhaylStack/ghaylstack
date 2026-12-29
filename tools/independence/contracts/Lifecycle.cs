using System.Net;
using FluentValidation;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Auth;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Framework.Web.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Mediator;
using Ghayl.ContractProbe;

[assembly: GhaylModule(typeof(Zeta), 2)]
[assembly: GhaylModule(typeof(Alpha), 2)]
[assembly: GhaylModule(typeof(Head), -1)]
[assembly: GhaylModule(typeof(Zeta), -3)]
[assembly: GhaylModule(typeof(string), -10)]

namespace Ghayl.ContractProbe;

public sealed record Marker(string Name);
public sealed class MarkerValidator : AbstractValidator<Marker>
{
    public MarkerValidator() { RuleFor(marker => marker.Name).NotEmpty(); }
}

public abstract class Participant : IModule
{
    public List<string> Visits { get; } = [];

    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton(this);
        Visits.Add("registration");
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => Visits.Add("routes");

    public void ConfigureMiddleware(IApplicationBuilder app) => Visits.Add("middleware");
}

public sealed class Head : Participant;
public sealed class Alpha : Participant;
public sealed class Zeta : Participant;

internal sealed partial class Checks
{
    private static IHostApplicationBuilder IsolatedHost()
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        host.Configuration["OpenTelemetryOptions:Enabled"] = "false";
        return host;
    }

    private void Modules()
    {
        Case("07.declarations", () =>
        {
            Check(new GhaylModuleAttribute(typeof(Alpha)).Order == 0, "default order");
            Throws<ArgumentNullException>(() => new GhaylModuleAttribute(null!));
            Throws<ArgumentNullException>(() => ModuleLoader.AddModules(null!));
        });

        var assembly = typeof(Alpha).Assembly;
        Case("07.lifecycle", () =>
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "ContractProbe" });
            builder.Configuration.Sources.Clear();
            Check(ReferenceEquals(builder, builder.AddModules(assembly, assembly)), "registration receiver");
            builder.AddModules(assembly);
            using var app = builder.Build();
            var participants = app.Services.GetServices<Participant>().ToArray();
            Check(participants.Select(p => p.GetType().Name).SequenceEqual(["Head", "Alpha", "Zeta"]),
                "deduplicate first, then order, then type name");
            Check(ReferenceEquals(app.UseModuleMiddlewares(), app) && ReferenceEquals(app.MapModules(), app),
                "pipeline receivers");
            Check(participants.All(p => p.Visits.SequenceEqual(["registration", "middleware", "routes"])),
                "single-instance lifecycle");
            using var first = app.Services.CreateScope();
            using var second = app.Services.CreateScope();
            var validator = first.ServiceProvider.GetRequiredService<IValidator<Marker>>();
            Check(ReferenceEquals(validator, first.ServiceProvider.GetRequiredService<IValidator<Marker>>())
                && !ReferenceEquals(validator, second.ServiceProvider.GetRequiredService<IValidator<Marker>>()),
                "validator lifetime");
        });
        Case("07.independent-hosts", () =>
        {
            var serviceSets = new[] { IsolatedHost(), IsolatedHost() };
            Parallel.ForEach(serviceSets, host => host.AddModules(assembly));
            var registrations = serviceSets.Select(host => host.Services
                .Where(service => service.ServiceType == typeof(Participant)).ToArray()).ToArray();
            Check(registrations.All(set => set.Length == 3), "missing registration in another host");
            Check(!ReferenceEquals(registrations[0][0].ImplementationInstance, registrations[1][0].ImplementationInstance),
                "cross-host module reuse");
        });
    }

    private static ForwardedHeadersOptions Forwarding(params (string Key, string Value)[] settings)
    {
        var host = IsolatedHost();
        foreach (var setting in settings)
            host.Configuration["TrustedProxyOptions:" + setting.Key] = setting.Value;
        Platform.Register(host);
        using var services = host.Services.BuildServiceProvider();
        return services.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value;
    }

    private void Injection()
    {
        Case("08.options-and-receiver", () =>
        {
            Throws<ArgumentNullException>(() => Platform.Register(null));
            var builder = IsolatedHost();
            var visited = 0;
            var result = Platform.Register(builder, options =>
            {
                visited++;
                Check(options.EnableCors && options.EnableIdempotency && options.EnableOpenApi && options.EnableOpenTelemetry,
                    "enabled services");
                Check(!options.EnableCaching && !options.EnableJobs && !options.EnableMailing && !options.EnableSse
                    && !options.EnableQuotas && !options.EnableRealtime && !options.EnableFeatureFlags, "opt-in services");
            });
            Check(visited == 1 && ReferenceEquals(result, builder), "callback once and fluent identity");
            var pipeline = new GhaylPipelineOptions();
            Check(pipeline is { UseCors: true, UseOpenApi: true, ServeStaticFiles: true, MapModules: true,
                MapSseEndpoints: false, MapRealtime: false, UseQuotas: false }, "pipeline defaults");
        });
        Case("08.service-lifetimes", () =>
        {
            var builder = IsolatedHost();
            Platform.Register(builder, options => options.EnableCaching = true);
            foreach (var type in new[] { typeof(CurrentUserMiddleware), typeof(IFrontendOriginResolver) })
                Check(builder.Services.Single(d => d.ServiceType == type).Lifetime == ServiceLifetime.Scoped,
                    $"request scope of {type.Name}");
            Check(builder.Services.Single(d => d.ServiceType == typeof(IPipelineBehavior<,>) &&
                d.ImplementationType == typeof(ValidationBehavior<,>)).Lifetime == ServiceLifetime.Transient,
                "one transient validation stage");
            using var provider = builder.Services.BuildServiceProvider();
            Check(provider.GetRequiredService<IDistributedCache>() is MemoryDistributedCache, "no Redis fallback");
        });
        Case("08.proxy-loopback", () =>
        {
            var actual = Forwarding();
            var defaults = new ForwardedHeadersOptions();
            Check(actual.ForwardLimit == 1 && actual.ForwardedHeaders ==
                (ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto), "for and proto only");
            Check(actual.KnownProxies.SequenceEqual(defaults.KnownProxies)
                && actual.KnownIPNetworks.SequenceEqual(defaults.KnownIPNetworks), "loopback only");
        });
        Case("08.proxy-exact-allowlist", () =>
        {
            var ip = Forwarding(("KnownProxies:0", "192.0.2.12"), ("ForwardLimit", "2"));
            Check(ip.KnownIPNetworks.Count == 0 && ip.KnownProxies.Single().Equals(IPAddress.Parse("192.0.2.12"))
                && ip.ForwardLimit == 2, "explicit proxy replaces framework defaults");
            var subnet = Forwarding(("KnownNetworks:0", "2001:db8::/48"));
            Check(subnet.KnownProxies.Count == 0
                && subnet.KnownIPNetworks.Single().Equals(System.Net.IPNetwork.Parse("2001:db8::/48")), "CIDR isolation");
        });
        Case("08.proxy-reject-invalid", () =>
        {
            foreach (var invalid in new[] { ("KnownProxies:0", "invalid"), ("KnownNetworks:0", "192.0.2.0/33"),
                        ("ForwardLimit", "0"), ("ForwardLimit", "-1") })
            {
                var message = Throws<InvalidOperationException>(() => Forwarding(invalid)).Message;
                Check(message.Contains("TrustedProxyOptions:" + invalid.Item1.Split(':')[0], StringComparison.Ordinal)
                    && message.Contains(invalid.Item2, StringComparison.Ordinal), "invalid setting diagnostic");
            }
        });
    }
}
