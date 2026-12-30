using Microsoft.AspNetCore.Builder;

namespace GhaylStack.Modules.Auditing.Contracts;

public static class NoAuditEndpointExtensions
{
    public static TBuilder NoAudit<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Add(static endpoint => endpoint.Metadata.Add(new NoAuditAttribute { BodyOnly = false }));
        return builder;
    }

    public static TBuilder NoAuditBody<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Add(static endpoint => endpoint.Metadata.Add(new NoAuditAttribute { BodyOnly = true }));
        return builder;
    }
}
