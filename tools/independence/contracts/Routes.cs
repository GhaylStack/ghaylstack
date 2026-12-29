using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using FluentValidation;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Modules;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ghayl.ContractProbe;

internal static class Routes
{
    public static async Task<object> DescribeAsync()
    {
        // Never launch the host, migrations, workers, or job scheduler. Construct the
        // actual module routers with their own service descriptors and no secrets.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "ContractProbe",
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenTelemetryOptions:Enabled"] = "false",
            ["EventingOptions:UseHostedServiceDispatcher"] = "false",
            ["DatabaseOptions:ConnectionString"] = "Host=127.0.0.1;Port=1;Database=offline_contracts;Timeout=1",
            ["DatabaseOptions:MigrationsAssembly"] = "GhaylStack.Migrations.PostgreSQL",
            ["JwtOptions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
            ["JwtOptions:Issuer"] = "urn:ghayl:contract-probe",
            ["JwtOptions:Audience"] = "urn:ghayl:offline",
            ["OpenApiOptions:Title"] = "Route contract probe",
            ["OpenApiOptions:Description"] = "Disconnected route conventions",
            ["CachingOptions:Redis"] = "",
            ["Storage:Provider"] = "local"
        });

        var api = Assembly.Load("GhaylStack.Api");
        var assemblies = api.GetReferencedAssemblies()
            .Where(name => name.Name!.StartsWith("GhaylStack.Modules.", StringComparison.Ordinal)
                && !name.Name.EndsWith(".Contracts", StringComparison.Ordinal))
            .OrderBy(name => name.Name, StringComparer.Ordinal)
            .Select(Assembly.Load)
            .ToArray();

        // Register the real, generated mediator. The program under test owns the
        // generated implementation, so the probe adds no replacement handlers.
        builder.Services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);
        if (!builder.Services.Any(service => service.ServiceType == typeof(IMediator)))
            throw new InvalidOperationException("No generated mediator.");
        Platform.Register(builder, options =>
        {
            options.EnableCaching = true;
            options.EnableSse = true;
            options.EnableRealtime = true;
            options.EnableQuotas = true;
            options.EnableMailing = true;
            options.EnableOpenTelemetry = false;
            options.EnableJobs = false;
        });
        builder.Services.AddEventingCore(builder.Configuration);
        builder.AddModules(assemblies);
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        await using var app = builder.Build();

        Platform.Invoke(".OpenApi", "Use", "OpenApi", app, "/openapi/{documentName}.json");
        app.MapModules();
        Platform.Invoke(".Health", "Map", "HealthEndpoints", app);
        Platform.Invoke(".Sse", "Map", "SseEndpoints", app);
        Platform.Invoke(".Realtime", "Map", "Realtime", app);

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .OrderBy(endpoint => endpoint.RoutePattern.RawText, StringComparer.Ordinal)
            .ThenBy(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault(), StringComparer.Ordinal)
            .ToList();
        var services = app.Services.GetRequiredService<IServiceProviderIsService>();
        var auth = app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        // Authorization constructs IUserService, which requires the real job
        // adapter. Isolate its descriptors from mapping. Otherwise some modules
        // would enqueue maintenance jobs as a side effect of route discovery.
        IServiceCollection security = new ServiceCollection();
        foreach (var registration in builder.Services)
            security.Add(registration);
        security.AddTransient<IJobService, HangfireService>();
        await using var access = security.BuildServiceProvider();
        var entries = new List<object>();
        foreach (var route in routes)
        {
            var metadata = route.Metadata;
            var attributes = metadata.GetOrderedMetadata<IAuthorizeData>();
            var allowAnonymous = metadata.GetMetadata<IAllowAnonymous>() is not null;
            var policy = await AuthorizationPolicy.CombineAsync(auth, attributes, metadata.GetOrderedMetadata<AuthorizationPolicy>());
            var method = metadata.GetMetadata<MethodInfo>();
            var path = route.RoutePattern.RawText ?? throw new InvalidOperationException("Unnamed route pattern");
            var origin = method?.DeclaringType?.Assembly.GetName().Name;
            var owner = assemblies.SingleOrDefault(a => a.GetName().Name == origin)?.GetName().Name?.Split('.').Last();
            var required = metadata.GetOrderedMetadata<IRequiredPermissionMetadata>();
            var parameters = method?.GetParameters().Where(p => IsInput(p, services)).Select(Input).ToArray() ?? [];
            entries.Add(new
            {
                path,
                methods = metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [],
                owner = owner ?? "Platform",
                name = metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName,
                tags = metadata.GetMetadata<ITagsMetadata>()?.Tags ?? [],
                allowAnonymous,
                anonymousProbe = await AnonymousAsync(access, route, path),
                authMode = attributes.Count == 0 ? "fallback" : "explicit",
                policies = attributes.Select(a => new { a.Policy, a.Roles, a.AuthenticationSchemes }),
                schemes = policy?.AuthenticationSchemes ?? [],
                requirements = policy?.Requirements.Select(r => r.GetType().Name).Order(StringComparer.Ordinal) ?? Enumerable.Empty<string>(),
                permissionSets = required.Select(item => item.RequiredPermissions.Order(StringComparer.Ordinal)),
                limitPolicy = metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName,
                noRateLimit = metadata.GetMetadata<DisableRateLimitingAttribute>() != null,
                parameters,
                payload = metadata.GetOrderedMetadata<IAcceptsMetadata>().Select(a =>
                    new { type = TypeName(a.RequestType), a.IsOptional, a.ContentTypes }),
                responses = metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Select(r =>
                    new { r.StatusCode, type = TypeName(r.Type), r.ContentTypes }),
                version = metadata.GetMetadata<Asp.Versioning.ApiVersionMetadata>()?.Map(Asp.Versioning.ApiVersionMapping.Explicit
                    | Asp.Versioning.ApiVersionMapping.Implicit).ImplementedApiVersions.Select(value => value.ToString())
            });
        }
        var modules = assemblies.SelectMany(assembly => assembly.GetCustomAttributes<GhaylModuleAttribute>())
            .Select(attribute => new { name = attribute.ModuleType.Name, attribute.Order })
            .OrderBy(attribute => attribute.Order)
            .ThenBy(attribute => attribute.name, StringComparer.Ordinal);
        var handlers = assemblies.SelectMany(assembly => assembly.DefinedTypes)
            .Where(type => !type.IsAbstract && !type.IsInterface)
            .SelectMany(type => type.ImplementedInterfaces.Where(contract => contract.IsGenericType &&
                     (contract.GetGenericTypeDefinition() == typeof(ICommandHandler<,>) ||
                      contract.GetGenericTypeDefinition() == typeof(IQueryHandler<,>) ||
                      contract.GetGenericTypeDefinition() == typeof(IRequestHandler<,>) ||
                      contract.GetGenericTypeDefinition() == typeof(IValidator<>)))
                 .Select(contract => new
                 {
                     consumer = type.FullName,
                     role = contract.Name.Split('`')[0],
                     request = TypeName(contract.GetGenericArguments().First()),
                     response = contract.GetGenericArguments().Length == 2 ? TypeName(contract.GetGenericArguments()[1]) : null,
                     registered = services.IsService(contract)
                 }))
            .OrderBy(item => item.consumer, StringComparer.Ordinal)
            .ThenBy(item => item.request, StringComparer.Ordinal);
        var contracts = api.GetReferencedAssemblies()
            .Where(name => name.Name!.StartsWith("GhaylStack.Modules.", StringComparison.Ordinal)
                && name.Name.EndsWith(".Contracts", StringComparison.Ordinal))
            .Select(Assembly.Load)
            .SelectMany(assembly => assembly.ExportedTypes)
            .Where(type => !type.IsInterface && !type.IsAbstract)
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => new
            {
                name = type.FullName,
                values = type.IsEnum ? Enum.GetNames(type).Select(value =>
                    new { name = value, number = Enum.Format(type, Enum.Parse(type, value), "D") }) : null,
                properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .OrderBy(property => property.Name, StringComparer.Ordinal)
                    .Select(property => new
                    {
                        property.Name,
                        type = TypeName(property.PropertyType),
                        nullable = new NullabilityInfoContext().Create(property).ReadState.ToString(),
                        wireName = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name,
                        ignored = property.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition.ToString()
                    })
            });
        return new { modules, routes = entries, handlers, contracts };
    }

    private static async Task<string> AnonymousAsync(IServiceProvider provider, RouteEndpoint route, string path)
    {
        await using var scope = provider.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var context = new DefaultHttpContext { RequestServices = services };
        context.SetEndpoint(route);
        context.Request.Path = "/" + path.TrimStart('/');
        context.Request.Method = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.FirstOrDefault() ?? "GET";
        var continued = false;
        var middleware = new AuthorizationMiddleware(_ =>
        {
            continued = true;
            return Task.CompletedTask;
        }, services.GetRequiredService<IAuthorizationPolicyProvider>(), services);
        await middleware.Invoke(context);
        return continued ? "continued" : "blocked-" + context.Response.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static bool IsInput(ParameterInfo parameter, IServiceProviderIsService services)
    {
        var type = parameter.ParameterType;
        return type != typeof(CancellationToken) && type != typeof(HttpContext) &&
            type != typeof(HttpRequest) && type != typeof(HttpResponse) && type != typeof(ClaimsPrincipal)
            && !parameter.GetCustomAttributes().OfType<IFromServiceMetadata>().Any() && !services.IsService(type);
    }

    private static object Input(ParameterInfo parameter)
    {
        var attributes = parameter.GetCustomAttributes().ToArray();
        var source = attributes.Select(a => a switch
        {
            IFromBodyMetadata => "body",
            IFromRouteMetadata => "route",
            IFromHeaderMetadata => "header",
            IFromQueryMetadata => "query",
            IFromFormMetadata => "form",
            AsParametersAttribute => "composite",
            _ => null
        }).FirstOrDefault(value => value != null);
        return new
        {
            parameter.Name,
            type = TypeName(parameter.ParameterType),
            nullable = new NullabilityInfoContext().Create(parameter).ReadState.ToString(),
            parameter.HasDefaultValue,
            source = source ?? "inferred"
        };
    }

    // Drop assembly versions but preserve names, nullables, collection element
    // types and record shapes used by public endpoint metadata.
    private static string? TypeName(Type? type)
    {
        if (type == null) return null;
        if (type.IsArray) return TypeName(type.GetElementType()) + "[]";
        if (!type.IsGenericType) return type.FullName;
        var name = type.GetGenericTypeDefinition().FullName!.Split('`')[0];
        return name + "<" + string.Join(",", type.GetGenericArguments().Select(TypeName)) + ">";
    }
}
