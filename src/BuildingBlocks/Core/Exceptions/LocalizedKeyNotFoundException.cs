namespace GhaylStack.Framework.Core.Exceptions;

public sealed class LocalizedKeyNotFoundException : KeyNotFoundException, ILocalizableMessage
{
    public LocalizedKeyNotFoundException()
    {
    }

    public LocalizedKeyNotFoundException(string message) : base(message)
    {
    }

    public LocalizedKeyNotFoundException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public string? MessageKey { get; init; }
    public IReadOnlyList<object> MessageArgs { get; init; } = [];
    public Type? ResourceSource { get; init; }
}
