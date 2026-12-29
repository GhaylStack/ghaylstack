using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Framework.Web.Idempotency;

public sealed class IdempotentEndpointMetadata(TimeSpan? ttl)
{
    public static IdempotentEndpointMetadata Instance { get; } = new(null);
    public TimeSpan? Ttl { get; } = ttl;
}

public static class IdempotencyEndpointExtensions
{
    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.WithMetadata(IdempotentEndpointMetadata.Instance)
            .AddEndpointFilter<IdempotencyEndpointFilter>();
    }

    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder, TimeSpan ttl)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
        return builder.WithMetadata(new IdempotentEndpointMetadata(ttl))
            .AddEndpointFilter<IdempotencyEndpointFilter>();
    }
}
