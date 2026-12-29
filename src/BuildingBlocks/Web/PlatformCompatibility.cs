using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Framework.Web;

// Retain the original declaring type and method signatures for compiled and generated hosts.
[SuppressMessage("Naming", "CA1724", Justification = "Compiled hosts reference GhaylStack.Framework.Web.Extensions by its full name.")]
public static partial class Extensions
{
    public static IHostApplicationBuilder AddHeroPlatform(
        this IHostApplicationBuilder builder, Action<GhaylPlatformOptions>? configure = null)
        => builder.AddGhaylPlatform(configure);

    public static WebApplication UseHeroPlatform(
        this WebApplication app, Action<GhaylPipelineOptions>? configure = null)
        => app.UseGhaylPlatform(configure);
}
