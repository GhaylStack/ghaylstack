using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GhaylStack.Framework.Web.Mediator;

[SuppressMessage("Naming", "CA1724", Justification = "The public name is part of the mediator registration contract.")]
public static class Extensions
{
    /// <summary>Adds the validation stage to the source-generated mediator pipeline.</summary>
    /// <param name="services">The application's service registrations.</param>
    /// <param name="featureAssemblies">Retained for callers. Host generation determines the handlers.</param>
    public static IServiceCollection EnableMediator(this IServiceCollection services, params Assembly[] featureAssemblies)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(ServiceDescriptor.Transient(
            typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>)));

        return services;
    }
}
