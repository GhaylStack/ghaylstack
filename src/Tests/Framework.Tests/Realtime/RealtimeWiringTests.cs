using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Framework.Web.Sse;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class RealtimeWiringTests
{
    [Fact]
    public void NewWorkersRequireExplicitBackplanePrefixAndLegacyWorkersKeepTheirChannel()
    {
        ServiceCollection services = new();
        var unprefixed = Settings(null);
        Assert.Throws<InvalidOperationException>(() => services.AddGhaylRealtime(unprefixed));
        Assert.Empty(services);
        string compatibility = Channel(unprefixed, legacy: true);
        Assert.NotEmpty(compatibility);
        Assert.Equal(compatibility, Channel(Settings(string.Empty), legacy: true));
        string expected = RedisKeyPrefix.Normalize("acme") + "signalr";
        Assert.Equal(expected, Channel(Settings("acme"), legacy: false));
        Assert.Equal(expected, Channel(Settings("acme"), legacy: true));
        Assert.NotEqual(compatibility, expected);
    }

    [Fact]
    public void ExplicitGroupScopeNeverFallsBackToLegacyUserOrChannelAudiences()
    {
        Guid user = Guid.NewGuid();
        Guid channel = Guid.NewGuid();
        Assert.NotEqual($"user:{user:D}", RealtimeGroups.User("acme", user));
        Assert.NotEqual($"channel:{channel:D}", RealtimeGroups.Channel("acme", channel));
        Assert.NotEqual(RealtimeGroups.User("acme", user), RealtimeGroups.User("Acme", user));
        Assert.NotEqual(RealtimeGroups.User("acme", "Reader"), RealtimeGroups.User("acme", "reader"));
        Assert.NotEqual(RealtimeGroups.User("a:b", "c"), RealtimeGroups.User("a", "b:c"));
        Assert.Equal(RealtimeGroups.User("acme", user), RealtimeGroups.User("acme", user.ToString("D")));
        Assert.NotEqual(RealtimeGroups.Channel("acme", channel), RealtimeGroups.Channel("globex", channel));
        Assert.Throws<ArgumentException>(() => RealtimeGroups.Channel(" ", channel));
        Assert.Throws<ArgumentException>(() => RealtimeGroups.User("", user));
    }

    [Fact]
    public async Task HttpSurfacesKeepAuthenticationMetadataNamesRoutesAndSummaries()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddDistributedMemoryCache().AddGhaylRealtime(new ConfigurationBuilder().Build()).AddGhaylSse();
        await using WebApplication app = builder.Build();
        Assert.Same(app, app.MapGhaylRealtime());
        Assert.Same(app, app.MapGhaylSseEndpoints());
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().ToArray();
        RouteEndpoint hub = Assert.Single(routes, route => route.RoutePattern.RawText == "/api/v1/realtime/hub");
        Assert.NotNull(hub.Metadata.GetMetadata<IAuthorizeData>());
        RouteEndpoint presence = Find(routes, "GetPresence");
        Assert.Equal("/api/v1/realtime/presence", presence.RoutePattern.RawText);
        Assert.NotNull(presence.Metadata.GetMetadata<IAuthorizeData>());
        Assert.Equal("Snapshot online status for a comma-separated list of user ids.",
            presence.Metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary);
        RouteEndpoint issue = Find(routes, "SseToken");
        Assert.Equal("/api/v1/sse/token", issue.RoutePattern.RawText);
        Assert.NotNull(issue.Metadata.GetMetadata<IAuthorizeData>());
        Assert.Equal("Issue a short-lived SSE stream token", issue.Metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary);
        RouteEndpoint stream = Find(routes, "SseStream");
        Assert.Equal("/api/v1/sse/stream", stream.RoutePattern.RawText);
        Assert.NotNull(stream.Metadata.GetMetadata<IAllowAnonymous>());
        Assert.True(stream.Metadata.GetMetadata<IExcludeFromDescriptionMetadata>()?.ExcludeFromDescription);
        Assert.Equal("Server-Sent Events stream (authenticates via ?token= issued from /sse/token)",
            stream.Metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary);
    }

    private static RouteEndpoint Find(IEnumerable<RouteEndpoint> routes, string name) =>
        Assert.Single(routes, endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);

    private static IConfiguration Settings(string? prefix) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["CachingOptions:Redis"] = "cache.invalid:6379",
            [RedisKeyPrefix.ConfigurationKey] = prefix,
        }).Build();

    private static string Channel(IConfiguration settings, bool legacy)
    {
        ServiceCollection services = new();
        services.AddLogging();
        var returned = legacy ? services.AddHeroRealtime(settings) : services.AddGhaylRealtime(settings);
        Assert.Same(services, returned);
        using var root = services.BuildServiceProvider(validateScopes: true);
        return root.GetRequiredService<IOptions<RedisOptions>>().Value.Configuration.ChannelPrefix.ToString();
    }
}
