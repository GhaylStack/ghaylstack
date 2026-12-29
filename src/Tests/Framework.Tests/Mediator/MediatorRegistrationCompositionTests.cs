using System.Diagnostics;
using GhaylStack.Framework.Web.Mediator;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GhaylStack.Framework.Tests.Mediator;

public sealed class MediatorRegistrationCompositionTests
{
    private readonly record struct Lookup(int Id) : IQuery<int>;

    [Fact]
    public void NullCollectionIsRejected()
    {
        Assert.Throws<ArgumentNullException>("services", () =>
            GhaylStack.Framework.Web.Mediator.Extensions.EnableMediator(null!));
    }

    [Fact]
    public void RepeatedCallsOnlyAddOneOpenTransientAndDoNotScanAssemblies()
    {
        var services = new ServiceCollection();
        Assert.Same(services, services.EnableMediator(typeof(Lookup).Assembly));
        Assert.Same(services, services.EnableMediator());

        var descriptor = Assert.Single(services);
        Assert.Equal(typeof(IPipelineBehavior<,>), descriptor.ServiceType);
        Assert.Equal(typeof(ValidationBehavior<,>), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Transient, descriptor.Lifetime);
    }

    [Fact]
    public void ValidationCoexistsWithAnIndependentlyScopedTracingStage()
    {
        using var source = new ActivitySource(nameof(MediatorRegistrationCompositionTests));
        var services = new ServiceCollection();
        services.AddSingleton(source);
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(MediatorTracingBehavior<,>));
        services.EnableMediator();
        services.EnableMediator(typeof(Lookup).Assembly);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var firstCall = Resolve(first);
        var sameScope = Resolve(first);
        var otherScope = Resolve(second);
        Assert.Same(firstCall.Tracing, sameScope.Tracing);
        Assert.NotSame(firstCall.Tracing, otherScope.Tracing);
        Assert.NotSame(firstCall.Validation, sameScope.Validation);
        Assert.NotSame(firstCall.Validation, otherScope.Validation);
    }

    private static (MediatorTracingBehavior<Lookup, int> Tracing, ValidationBehavior<Lookup, int> Validation) Resolve(
        IServiceScope scope)
    {
        var pipeline = scope.ServiceProvider.GetServices<IPipelineBehavior<Lookup, int>>().ToArray();
        return (
            Assert.Single(pipeline.OfType<MediatorTracingBehavior<Lookup, int>>()),
            Assert.Single(pipeline.OfType<ValidationBehavior<Lookup, int>>()));
    }
}
