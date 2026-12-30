using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Framework.Web.Idempotency;

public sealed class IdempotentEndpointMetadata(TimeSpan? ttl)
{
    /// <summary>Defers the lifetime choice to the filter's configured default.</summary>
    public static IdempotentEndpointMetadata Instance { get; } = new(ttl: null);

    public TimeSpan? Ttl { get; } = ttl;
}

public static class IdempotencyEndpointExtensions
{
    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder)
    {
        return Register(builder, lifetime: null);
    }

    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder, TimeSpan ttl)
    {
        return Register(builder, ttl);
    }

    private static RouteHandlerBuilder Register(RouteHandlerBuilder builder, TimeSpan? lifetime)
    {
        ArgumentNullException.ThrowIfNull(builder);

        IdempotentEndpointMetadata marker = IdempotentEndpointMetadata.Instance;
        if (lifetime is TimeSpan ttl)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
            marker = new IdempotentEndpointMetadata(ttl);
        }

        return builder.WithMetadata(marker).AddEndpointFilter<IdempotencyEndpointFilter>();
    }
}
