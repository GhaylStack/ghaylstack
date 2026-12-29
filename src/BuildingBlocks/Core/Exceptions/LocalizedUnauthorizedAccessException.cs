namespace GhaylStack.Framework.Core.Exceptions;

public sealed class LocalizedUnauthorizedAccessException : UnauthorizedAccessException, ILocalizableMessage
{
    public LocalizedUnauthorizedAccessException()
    {
    }

    public LocalizedUnauthorizedAccessException(string message) : base(message)
    {
    }

    public LocalizedUnauthorizedAccessException(string message, Exception innerException) : base(message, innerException)
    {
    }

    public string? MessageKey { get; init; }
    public IReadOnlyList<object> MessageArgs { get; init; } = [];
    public Type? ResourceSource { get; init; }
}
