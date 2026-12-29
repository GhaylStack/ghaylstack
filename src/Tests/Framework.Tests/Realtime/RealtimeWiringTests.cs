using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Framework.Web.Sse;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using StackExchange.Redis;
using Xunit;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class RealtimeWiringTests
{
    [Fact]
    public void RedisRequiresANamespaceAndPrefixedWorkersIgnoreTheDedicatedChannel()
    {
        ServiceCollection services = new();
        var unprefixed = Settings(null);
        Assert.Throws<InvalidOperationException>(() => services.AddGhaylRealtime(unprefixed));
        Assert.Empty(services);
        string compatibility = Channel(unprefixed, dedicated: true);
        Assert.Equal("shared-v1", compatibility);
        Assert.Equal(compatibility, Channel(Settings(string.Empty), dedicated: true));
        string expected = RedisKeyPrefix.Normalize("acme") + "signalr";
        Assert.Equal(expected, Channel(Settings("acme"), dedicated: false));
        Assert.Equal(expected, Channel(Settings("acme"), dedicated: true));
        Assert.Equal(expected, Channel(Settings("acme:"), dedicated: true));
        Assert.NotEqual(expected, Channel(Settings("globex"), dedicated: true));
        Assert.NotEqual(compatibility, expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("acme")]
    [InlineData("acme:")]
    public void TransportOnlyRedisRegistrationProvidesOneLazyContainerOwnedConnection(string? prefix)
    {
        ServiceCollection services = new();
        // ASP.NET supplies host lifetime even in a minimal SignalR-only application.
        services.AddSingleton(Substitute.For<IHostApplicationLifetime>());
        services.AddLogging().AddGhaylRealtime(Settings(prefix, dedicated: true));
        var connection = Assert.Single(services, service => service.ServiceType == typeof(IConnectionMultiplexer));
        Assert.Equal(ServiceLifetime.Singleton, connection.Lifetime);
        Assert.NotNull(connection.ImplementationFactory);
        Assert.Null(connection.ImplementationInstance);
        using var root = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
        var registry = root.GetRequiredService<IServiceProviderIsService>();
        Assert.True(registry.IsService(typeof(IConnectionMultiplexer)));
        Assert.False(registry.IsService(typeof(IChannelMembershipChecker)));
        Assert.False(registry.IsService(typeof(IUserChannelLookup)));
    }

    [Fact]
    public void LocalTransportDoesNotInstallARedisConnection()
    {
        ServiceCollection services = new();
        services.AddGhaylRealtime(new ConfigurationBuilder().Build());
        Assert.DoesNotContain(services, service => service.ServiceType == typeof(IConnectionMultiplexer));
    }

    [Fact]
    public async Task HostConnectionIsReusedAndFailedInvalidationSubscriptionPreventsStartup()
    {
        var connection = Substitute.For<IConnectionMultiplexer>();
        var subscriber = Substitute.For<ISubscriber>();
        connection.GetSubscriber().Returns(subscriber);
        var unavailable = new InvalidOperationException("Test subscription unavailable.");
        subscriber.SubscribeAsync(Arg.Any<RedisChannel>()).Returns(Task.FromException<ChannelMessageQueue>(unavailable));

        ServiceCollection services = new();
        services.AddLogging().AddSingleton(connection).AddSingleton(Substitute.For<IHubContext<AppHub>>());
        services.AddGhaylRealtime(Settings("acme"));
        Assert.Single(services, service => service.ServiceType == typeof(IConnectionMultiplexer));
        using (var root = services.BuildServiceProvider(validateScopes: true))
        {
            Assert.Same(connection, root.GetRequiredService<IConnectionMultiplexer>());
            var revoker = root.GetRequiredService<IRealtimeMembershipRevoker>();
            var listener = Assert.Single(root.GetServices<IHostedService>(), service => ReferenceEquals(service, revoker));
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(
                () => listener.StartAsync(TestContext.Current.CancellationToken));
            Assert.Same(unavailable, failure);
        }

        connection.DidNotReceive().Dispose();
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
        Assert.Single(hub.Metadata.GetOrderedMetadata<IAuthorizeData>());
        RouteEndpoint negotiate = Assert.Single(routes,
            route => route.RoutePattern.RawText == "/api/v1/realtime/hub/negotiate");
        Assert.Single(negotiate.Metadata.GetOrderedMetadata<IAuthorizeData>());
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

    [Theory]
    [InlineData("acme:signalr")]
    [InlineData("two words")]
    [InlineData("a*")]
    [InlineData("a?b")]
    [InlineData("{key}")]
    [InlineData(" ")]
    [InlineData("")]
    [InlineData("[a]")]
    public void RejectsAmbiguousDedicatedChannelsBeforeRegisteringServices(string channel)
    {
        var configuration = Settings(null);
        configuration["RealtimeOptions:UnprefixedChannel"] = channel;
        ServiceCollection services = new();
        Assert.Throws<InvalidOperationException>(() => services.AddGhaylRealtime(configuration));
        Assert.Empty(services);
    }

    [Fact]
    public void DedicatedChannelIsBoundedAndLiteral()
    {
        var configuration = Settings(string.Empty);
        string channel = new('z', 128);
        configuration["RealtimeOptions:UnprefixedChannel"] = channel;
        Assert.Equal(channel, Channel(configuration, dedicated: false));
        configuration["RealtimeOptions:UnprefixedChannel"] = channel + ".";
        Assert.Throws<InvalidOperationException>(() => Channel(configuration, dedicated: false));
    }

    private static RouteEndpoint Find(IEnumerable<RouteEndpoint> routes, string name) =>
        Assert.Single(routes, endpoint => endpoint.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);

    private static IConfiguration Settings(string? prefix, bool dedicated = false) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["CachingOptions:Redis"] = "cache.invalid:6379",
            [RedisKeyPrefix.ConfigurationKey] = prefix,
            ["RealtimeOptions:UnprefixedChannel"] = dedicated ? "shared-v1" : null,
        }).Build();

    private static string Channel(IConfiguration settings, bool dedicated)
    {
        ServiceCollection services = new();
        services.AddLogging();
        if (dedicated)
        {
            settings["RealtimeOptions:UnprefixedChannel"] = "shared-v1";
        }

        var returned = services.AddGhaylRealtime(settings);
        Assert.Same(services, returned);
        using var root = services.BuildServiceProvider(validateScopes: true);
        return root.GetRequiredService<IOptions<RedisOptions>>().Value.Configuration.ChannelPrefix.ToString();
    }
}
