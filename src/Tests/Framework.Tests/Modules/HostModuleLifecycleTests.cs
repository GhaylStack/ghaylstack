using System.Reflection;
using FluentValidation;
using GhaylStack.Framework.Web.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace GhaylStack.Framework.Tests.Modules;

public sealed class HostModuleLifecycleTests
{
    [Fact]
    public void DeclarationRetainsTypeAndOrderAndRejectsNull()
    {
        var declaration = new GhaylModuleAttribute(typeof(Alpha));
        Assert.Equal(typeof(Alpha), declaration.ModuleType);
        Assert.Equal(0, declaration.Order);
        Assert.Equal(-10, Declare<Beta>(-10).Order);
        Assert.Throws<ArgumentNullException>("moduleType", () => new GhaylModuleAttribute(null!));
    }

    [Fact]
    public void NullInputsFailBeforeRegistration()
    {
        Assert.Throws<ArgumentNullException>("builder", () => ModuleLoader.AddModules(null!));
        Assert.Throws<ArgumentNullException>("assemblies", () => CreateBuilder().AddModules(null!));
        Assert.Throws<ArgumentException>("assemblies", () => CreateBuilder().AddModules(typeof(IModule).Assembly, null!));
        Assert.Throws<ArgumentNullException>("app", () => ModuleLoader.UseModuleMiddlewares(null!));
        Assert.Throws<ArgumentNullException>("endpoints", () => ModuleLoader.MapModules(null!));
    }

    [Fact]
    public async Task FirstHintWinsAndEveryPhaseUsesTheSameOrderedInstances()
    {
        var first = new Declarations(Declare<Beta>(20), Declare<Alpha>(20), new(typeof(object), 1));
        var next = new Declarations(Declare<Beta>(-5), Declare<Gamma>(10));
        var builder = CreateBuilder();

        Assert.Same(builder, builder.AddModules(first, next, first));
        Assert.Same(builder, builder.AddModules(next));
        await using var app = builder.Build();
        var configured = app.Services.GetServices<Recorder>().ToArray();
        Assert.Collection(configured,
            module => Assert.IsType<Gamma>(module),
            module => Assert.IsType<Alpha>(module),
            module => Assert.IsType<Beta>(module));

        var calls = app.Services.GetRequiredService<Calls>();
        Assert.Empty(calls.Middleware);
        Assert.Empty(calls.Endpoints);
        Assert.Same(app, app.UseModuleMiddlewares());
        Assert.Equal(configured, calls.Middleware);
        Assert.Empty(calls.Endpoints);
        Assert.Same(app, app.MapModules());
        Assert.Equal(configured, calls.Endpoints);
    }

    [Fact]
    public async Task AModuleCanOptOutOfMiddleware()
    {
        var builder = CreateBuilder();
        builder.AddModules(new Declarations(Declare<EndpointsOnly>()));
        await using var app = builder.Build();
        app.UseModuleMiddlewares();
        app.MapModules();

        var calls = app.Services.GetRequiredService<Calls>();
        Assert.Empty(calls.Middleware);
        Assert.Same(app.Services.GetRequiredService<EndpointsOnly>(), Assert.Single(calls.Endpoints));
    }

    [Fact]
    public async Task EmptyAndUnregisteredHostsIgnoreOtherHostsModules()
    {
        var configured = CreateBuilder();
        configured.AddModules(new Declarations(Declare<Alpha>()));
        await using var active = configured.Build();

        var empty = CreateBuilder();
        empty.AddModules(new Declarations());
        await using var noModules = empty.Build();
        await using var noRegistration = CreateBuilder().Build();
        foreach (var app in new[] { noModules, noRegistration })
        {
            Assert.Same(app, app.UseModuleMiddlewares());
            Assert.Same(app, app.MapModules());
            Assert.Empty(app.Services.GetRequiredService<Calls>().Middleware);
            Assert.Empty(app.Services.GetRequiredService<Calls>().Endpoints);
        }

        active.MapModules();
        Assert.IsType<Alpha>(Assert.Single(active.Services.GetRequiredService<Calls>().Endpoints));
    }

    [Fact]
    public async Task ConcurrentHostsCanSelectDifferentModulesAndShareNoInstances()
    {
        var left = CreateBuilder();
        var right = CreateBuilder();
        var token = TestContext.Current.CancellationToken;
        await Task.WhenAll(
            Task.Run(() => left.AddModules(new Declarations(Declare<Alpha>(), Declare<Beta>())), token),
            Task.Run(() => right.AddModules(new Declarations(Declare<Alpha>(), Declare<Gamma>())), token));

        await using var first = left.Build();
        await using var second = right.Build();
        second.UseModuleMiddlewares();
        first.MapModules();
        first.UseModuleMiddlewares();
        second.MapModules();

        var a = first.Services.GetRequiredService<Calls>();
        var b = second.Services.GetRequiredService<Calls>();
        Assert.Collection(a.Endpoints, m => Assert.IsType<Alpha>(m), m => Assert.IsType<Beta>(m));
        Assert.Collection(b.Endpoints, m => Assert.IsType<Alpha>(m), m => Assert.IsType<Gamma>(m));
        Assert.NotSame(a.Endpoints[0], b.Endpoints[0]);
        Assert.Equal(a.Endpoints, a.Middleware);
        Assert.Equal(b.Endpoints, b.Middleware);
    }

    [Fact]
    public async Task ConcurrentRegistrationOnOneBuilderConfiguresOnlyOnce()
    {
        var builder = CreateBuilder();
        var source = new Declarations(Declare<Alpha>());
        var token = TestContext.Current.CancellationToken;

        var registrations = await Task.WhenAll(Enumerable.Range(0, 12)
            .Select(_ => Task.Run(() => builder.AddModules(source), token)));
        Assert.All(registrations, result => Assert.Same(builder, result));

        await using var app = builder.Build();
        var module = Assert.Single(app.Services.GetServices<Recorder>());
        app.MapModules();
        Assert.Same(module, Assert.Single(app.Services.GetRequiredService<Calls>().Endpoints));
    }

    [Fact]
    public void ExplicitAssembliesRegisterPublicValidatorsOncePerScope()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        var source = new Declarations { Exports = [typeof(InlineValidator<GhaylModuleAttribute>)] };
        builder.AddModules(source, source);
        builder.AddModules(source);

        using var host = builder.Build();
        using var first = host.Services.CreateScope();
        using var second = host.Services.CreateScope();
        var validator = Assert.Single(first.ServiceProvider.GetServices<IValidator<GhaylModuleAttribute>>());
        Assert.IsType<InlineValidator<GhaylModuleAttribute>>(validator);
        Assert.Same(validator, first.ServiceProvider.GetRequiredService<IValidator<GhaylModuleAttribute>>());
        Assert.NotSame(validator, second.ServiceProvider.GetRequiredService<IValidator<GhaylModuleAttribute>>());
    }

    [Fact]
    public void APreRegisteredInstanceCannotReplaceThePublicParameterlessConstructor()
    {
        var builder = CreateBuilder();
        builder.Services.AddSingleton(new NeedsHost(builder));
        var source = new Declarations(new GhaylModuleAttribute(typeof(NeedsHost)));

        Assert.Throws<MissingMethodException>(() => builder.AddModules(source));
    }

    [Fact]
    public async Task ConstructorFailureStopsStartupWithoutPublishingModules()
    {
        var builder = CreateBuilder();
        var source = new Declarations(Declare<Alpha>(), Declare<BrokenConstructor>(1));

        var error = Assert.Throws<TargetInvocationException>(() => builder.AddModules(source));
        Assert.IsType<InvalidOperationException>(error.InnerException);
        await using var app = builder.Build();
        app.MapModules();
        Assert.Empty(app.Services.GetRequiredService<Calls>().Endpoints);
    }

    [Fact]
    public async Task AHookFailureStopsItsPhaseAndPropagatesToTheHost()
    {
        var builder = CreateBuilder();
        builder.AddModules(new Declarations(Declare<Alpha>(1), Declare<BrokenHooks>(2), Declare<Beta>(3)));
        await using var app = builder.Build();

        Assert.Throws<InvalidOperationException>(() => app.UseModuleMiddlewares());
        var calls = app.Services.GetRequiredService<Calls>();
        Assert.IsType<Alpha>(Assert.Single(calls.Middleware));
        Assert.Empty(calls.Endpoints);

        Assert.Throws<InvalidOperationException>(() => app.MapModules());
        Assert.Same(calls.Middleware[0], Assert.Single(calls.Endpoints));
    }

    [Fact]
    public async Task AFailedBuilderCannotReplayPartialConfigurationOrAffectTheNextHost()
    {
        var builder = CreateBuilder();
        var source = new Declarations(Declare<Alpha>(), Declare<BrokenConfiguration>(1));
        var healthy = new Declarations(Declare<Beta>());

        var error = Assert.Throws<InvalidOperationException>(() => builder.AddModules(source));
        Assert.Same(error, Assert.Throws<InvalidOperationException>(() => builder.AddModules(healthy)));
        await using var failed = builder.Build();
        failed.UseModuleMiddlewares();
        failed.MapModules();
        Assert.Empty(failed.Services.GetRequiredService<Calls>().Middleware);
        Assert.Empty(failed.Services.GetRequiredService<Calls>().Endpoints);

        var next = CreateBuilder();
        next.AddModules(healthy);
        await using var app = next.Build();
        app.MapModules();
        Assert.IsType<Beta>(Assert.Single(app.Services.GetRequiredService<Calls>().Endpoints));
    }

    private static GhaylModuleAttribute Declare<T>(int order = 0) where T : IModule, new() =>
        new(typeof(T), order);

    private static WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore();
        builder.Services.AddSingleton(new Calls());
        return builder;
    }

    // Keep simulated declarations out of the test assembly and process-wide discovery.
    private sealed class Declarations(params GhaylModuleAttribute[] attributes) : Assembly
    {
        public Type[] Exports { get; init; } = [];

        public override object[] GetCustomAttributes(Type attributeType, bool inherit) =>
            attributes.Where(attributeType.IsInstanceOfType).ToArray();

        public override Type[] GetExportedTypes() => Exports;
    }

    private sealed class Calls
    {
        public List<IModule> Middleware { get; } = [];
        public List<IModule> Endpoints { get; } = [];
    }

    internal abstract class Recorder : IModule
    {
        public virtual void ConfigureServices(IHostApplicationBuilder builder) =>
            builder.Services.AddSingleton(this);

        public void ConfigureMiddleware(IApplicationBuilder app) =>
            app.ApplicationServices.GetRequiredService<Calls>().Middleware.Add(this);

        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            endpoints.ServiceProvider.GetRequiredService<Calls>().Endpoints.Add(this);
    }

    private sealed class Alpha : Recorder;
    private sealed class Beta : Recorder;
    private sealed class Gamma : Recorder;

    private sealed class EndpointsOnly : IModule
    {
        public void ConfigureServices(IHostApplicationBuilder builder) =>
            builder.Services.AddSingleton(this);

        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            endpoints.ServiceProvider.GetRequiredService<Calls>().Endpoints.Add(this);
    }

    private sealed class NeedsHost : Recorder
    {
        public NeedsHost(IHostApplicationBuilder builder) => ArgumentNullException.ThrowIfNull(builder);
    }

    internal sealed class BrokenConstructor : Recorder
    {
        public BrokenConstructor() => throw new InvalidOperationException("Construction failed.");
    }

    private sealed class BrokenHooks : IModule
    {
        public void ConfigureServices(IHostApplicationBuilder builder) => ArgumentNullException.ThrowIfNull(builder);

        public void ConfigureMiddleware(IApplicationBuilder app) =>
            throw new InvalidOperationException("Middleware failed.");

        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            throw new InvalidOperationException("Mapping failed.");
    }

    private sealed class BrokenConfiguration : Recorder
    {
        public override void ConfigureServices(IHostApplicationBuilder builder) =>
            throw new InvalidOperationException("Configuration failed.");
    }
}
