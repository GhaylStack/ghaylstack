namespace GhaylStack.Framework.Core.Context;

public interface IRequestContext
{
    string? IpAddress { get; }
    string? UserAgent { get; }
    string? Origin { get; }
    string ClientId { get; }
}
