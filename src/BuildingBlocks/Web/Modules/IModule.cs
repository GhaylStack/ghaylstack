using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Framework.Web.Modules;

/// <summary>One instance participates in all three startup phases of a host.</summary>
public interface IModule
{
    void ConfigureServices(IHostApplicationBuilder builder);

    void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Modules without request middleware can rely on the host's pipeline.
    }

    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
