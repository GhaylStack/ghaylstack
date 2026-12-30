namespace GhaylStack.Framework.Web.TrustedProxy;

/// <summary>Identifies trusted forwarding hops by individual address or network in CIDR notation.</summary>
public sealed class TrustedProxyOptions
{
    public string[] KnownProxies { get; init; } = [];

    public string[] KnownNetworks { get; init; } = [];

    /// <summary>Maximum number of proxy hops to process in forwarded headers.</summary>
    public int ForwardLimit { get; init; } = 1;
}
