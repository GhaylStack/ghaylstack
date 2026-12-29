namespace GhaylStack.Framework.Core.Exceptions;

public interface ILocalizableMessage
{
    string? MessageKey { get; }
    IReadOnlyList<object> MessageArgs { get; }
    Type? ResourceSource { get; }
}
