using System.Collections.Immutable;
using System.Net;

namespace GhaylStack.Framework.Core.Exceptions;

public class CustomException : Exception, ILocalizableMessage
{
    public CustomException() : this("An error occurred.")
    {
    }

    public CustomException(string message) : this(message, errors: null)
    {
    }

    public CustomException(string message, Exception innerException)
        : this(message, innerException, errors: null)
    {
    }

    public CustomException(
        string message,
        IEnumerable<string>? errors,
        HttpStatusCode statusCode = HttpStatusCode.InternalServerError)
        : base(message)
    {
        ErrorMessages = Capture(errors);
        StatusCode = statusCode;
    }

    public CustomException(
        string message,
        Exception innerException,
        IEnumerable<string>? errors,
        HttpStatusCode statusCode = HttpStatusCode.InternalServerError)
        : base(message, innerException)
    {
        ErrorMessages = Capture(errors);
        StatusCode = statusCode;
    }

    public CustomException(string message, Exception innerException, HttpStatusCode statusCode)
        : this(message, innerException, errors: null, statusCode)
    {
    }

    public IReadOnlyList<string> ErrorMessages { get; }
    public HttpStatusCode StatusCode { get; }
    public string? MessageKey { get; private set; }
    public IReadOnlyList<object> MessageArgs { get; private set; } = [];
    public Type? ResourceSource { get; private set; }

    public CustomException Localized<TResource>(string key, params object[] args) =>
        SetLocalization(key, args, typeof(TResource));

    public CustomException Localized(string key, params object[] args) =>
        SetLocalization(key, args, source: null);

    private static ImmutableList<string> Capture(IEnumerable<string>? errors) =>
        errors?.ToImmutableList() ?? ImmutableList<string>.Empty;

    private CustomException SetLocalization(string key, object[] args, Type? source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(args);

        // Delayed rendering must see the arguments that belonged to this key.
        MessageArgs = args.ToImmutableList();
        MessageKey = key;
        ResourceSource = source;
        return this;
    }
}
