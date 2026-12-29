using GhaylStack.Framework.Core.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Realtime;

internal sealed record RealtimeSettings(string KeyPrefix, string? BackplanePrefix);

public static class GhaylRealtimeExtensions
{
    public static IServiceCollection AddGhaylRealtime(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        string prefix = RedisKeyPrefix.Normalize(configuration[RedisKeyPrefix.ConfigurationKey]);
        string? redis = configuration["CachingOptions:Redis"];
        string? channel = null;
        if (!string.IsNullOrWhiteSpace(redis))
        {
            channel = prefix.Length > 0
                ? prefix + "signalr"
                : DedicatedChannel(configuration["RealtimeOptions:UnprefixedChannel"]);
        }

        var signalR = services.AddSignalR();
        if (channel is not null)
        {
            // Transport-only hosts still need a live subscription for membership changes.
            // The container disposes this lazy singleton. A host-supplied cache connection takes precedence.
            services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis!));
            signalR.AddStackExchangeRedis(redis!, options =>
                options.Configuration.ChannelPrefix = RedisChannel.Literal(channel));
        }

        services.TryAddSingleton(new RealtimeSettings(prefix, channel));
        services.TryAddSingleton<IPresenceTracker, PresenceTracker>();
        services.TryAddSingleton(provider =>
            (provider.GetRequiredService<IPresenceTracker>() as PresenceTracker)?.Sessions ?? new RealtimeSessions());
        services.TryAddSingleton(provider => new MembershipRevoker(
            provider.GetRequiredService<RealtimeSessions>(),
            provider.GetRequiredService<RealtimeSettings>(),
            provider.GetRequiredService<IHubContext<AppHub>>(),
            provider.GetRequiredService<ILogger<MembershipRevoker>>(),
            provider.GetService<IConnectionMultiplexer>()));
        services.TryAddSingleton<IRealtimeMembershipRevoker>(provider => provider.GetRequiredService<MembershipRevoker>());
        if (channel is not null)
        {
            services.AddHostedService(provider => provider.GetRequiredService<MembershipRevoker>());
        }
        return services;
    }

    // Never let a dedicated channel intersect a prefix-derived channel or a Redis glob.
    private static string DedicatedChannel(string? value)
    {
        if (value is not { Length: > 0 and <= 128 } ||
            value.Any(static c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
        {
            throw new InvalidOperationException(
                "Configure CachingOptions:KeyPrefix or a valid RealtimeOptions:UnprefixedChannel for Redis.");
        }

        return value;
    }

    public static IEndpointRouteBuilder MapGhaylRealtime(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        // The hub's authorization attribute applies to both connection and negotiation.
        endpoints.MapHub<AppHub>("/api/v1/realtime/hub", options => options.CloseOnAuthenticationExpiration = true);
        endpoints.MapGet("/api/v1/realtime/presence", GetPresence)
            .WithName("GetPresence")
            .WithSummary("Snapshot online status for a comma-separated list of user ids.")
            .RequireAuthorization();
        return endpoints;
    }

    private static IResult GetPresence(
        [FromQuery] string userIds,
        [FromServices] IPresenceTracker presence,
        HttpContext context)
    {
        RealtimeIdentity? caller = RealtimeIdentity.Resolve(context.User, context.RequestServices);
        if (caller is null)
        {
            return Results.Forbid();
        }

        string[] requested = userIds.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal).ToArray();
        string[] keys = requested.Select(id => new RealtimeIdentity(caller.TenantId, id).PresenceKey).ToArray();
        var statuses = presence.GetStatus(keys);
        return Results.Ok(requested.Select((id, index) => new
        {
            userId = id,
            online = statuses.GetValueOrDefault(keys[index]),
        }).ToArray());
    }
}
