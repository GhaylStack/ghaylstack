using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Auth;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.IO.Compression;
using Xunit;
using Platform = GhaylStack.Framework.Web.Extensions;

namespace Framework.Tests.Web;

public sealed class PlatformCompositionTests
{
    [Fact]
    public void OptionsKeepConservativeDefaults()
    {
        var services = new GhaylPlatformOptions();
        Assert.True(services.EnableCors);
        Assert.True(services.EnableOpenApi);
        Assert.True(services.EnableOpenTelemetry);
        Assert.True(services.EnableIdempotency);
        Assert.False(services.EnableJobs);
        Assert.False(services.EnableCaching);
        Assert.False(services.EnableMailing);
        Assert.False(services.EnableFeatureFlags);
        Assert.False(services.EnableSse);
        Assert.False(services.EnableRealtime);
        Assert.False(services.EnableQuotas);

        var pipeline = new GhaylPipelineOptions();
        Assert.True(pipeline.UseCors);
        Assert.True(pipeline.UseOpenApi);
        Assert.True(pipeline.ServeStaticFiles);
        Assert.True(pipeline.MapModules);
        Assert.False(pipeline.MapSseEndpoints);
        Assert.False(pipeline.MapRealtime);
        Assert.False(pipeline.UseQuotas);
    }

    [Fact]
    public void NullReceiversFailAtThePublicBoundary()
    {
        Assert.Throws<ArgumentNullException>("builder", () => Platform.AddGhaylPlatform(null!));
        Assert.Throws<ArgumentNullException>("builder", () => Platform.AddHeroPlatform(null!));
        Assert.Throws<ArgumentNullException>("app", () => Platform.UseGhaylPlatform(null!));
        Assert.Throws<ArgumentNullException>("app", () => Platform.UseHeroPlatform(null!));
    }

    [Fact]
    public void RegistrationUsesFreshOptionsAndReturnsEachHost()
    {
        var first = Host.CreateApplicationBuilder();
        var second = Host.CreateApplicationBuilder();
        var callbacks = new List<GhaylPlatformOptions>();
        void Configure(GhaylPlatformOptions options)
        {
            callbacks.Add(options);
            Assert.True(options.EnableOpenTelemetry);
            options.EnableOpenTelemetry = false;
            options.EnableOpenApi = false;
            options.EnableIdempotency = false;
            options.EnableCors = false;
        }

        Assert.Same(first, first.AddGhaylPlatform(Configure));
        Assert.Same(second, second.AddHeroPlatform(Configure));
        Assert.Equal(2, callbacks.Count);
        Assert.NotSame(callbacks[0], callbacks[1]);
        using var firstHost = first.Build();
        using var secondHost = second.Build();
        Assert.NotSame(firstHost.Services.GetRequiredService<IHttpContextAccessor>(),
            secondHost.Services.GetRequiredService<IHttpContextAccessor>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GenericHostHasRequestScopesAndNoExternalProbesForMemoryOnly(bool enableCaching)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["FrontendOptions:DefaultOrigin"] = "https://ui.example";
        builder.AddGhaylPlatform(options =>
        {
            options.EnableCaching = enableCaching;
            options.EnableOpenTelemetry = false;
            options.EnableOpenApi = false;
            options.EnableIdempotency = false;
            options.EnableCors = false;
        });

        var currentUser = Assert.Single(builder.Services, d => d.ServiceType == typeof(CurrentUserMiddleware));
        Assert.Equal(ServiceLifetime.Scoped, currentUser.Lifetime);
        var resolver = Assert.Single(builder.Services, d => d.ServiceType == typeof(IFrontendOriginResolver));
        Assert.Equal(ServiceLifetime.Scoped, resolver.Lifetime);
        Assert.Equal(typeof(FrontendOriginResolver), resolver.ImplementationType);
        var validation = Assert.Single(builder.Services, d =>
            d.ServiceType == typeof(IPipelineBehavior<,>) && d.ImplementationType == typeof(ValidationBehavior<,>));
        Assert.Equal(ServiceLifetime.Transient, validation.Lifetime);

        using var host = builder.Build();
        var services = host.Services;
        var health = services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.Contains(health, registration => registration.Name == "self");
        Assert.DoesNotContain(health, registration => registration.Name is "redis" or "hangfire");
        var frontend = services.GetRequiredService<IOptions<FrontendOptions>>().Value;
        Assert.Equal("https://ui.example", frontend.DefaultOrigin);
        Assert.True(services.GetRequiredService<IOptions<ResponseCompressionOptions>>().Value.EnableForHttps);
        Assert.Equal(CompressionLevel.Fastest, services.GetRequiredService<IOptions<BrotliCompressionProviderOptions>>().Value.Level);
        var compression = services.GetRequiredService<IResponseCompressionProvider>();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Headers.AcceptEncoding = "gzip, br";
        Assert.Equal("br", compression.GetCompressionProvider(context)?.EncodingName);
        context.Request.Headers.AcceptEncoding = "gzip";
        Assert.Equal("gzip", compression.GetCompressionProvider(context)?.EncodingName);

        using var first = services.CreateScope();
        using var second = services.CreateScope();
        var original = first.ServiceProvider.GetRequiredService<IFrontendOriginResolver>();
        Assert.Same(original, first.ServiceProvider.GetRequiredService<IFrontendOriginResolver>());
        Assert.NotSame(original, second.ServiceProvider.GetRequiredService<IFrontendOriginResolver>());
    }
}
