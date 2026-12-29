using System.Net;

namespace GhaylStack.Framework.Core.Exceptions;

public class UnauthorizedException : CustomException
{
    public UnauthorizedException() : this("Authentication failed.")
    {
        Localized("Error.AuthenticationFailed");
    }

    public UnauthorizedException(string message)
        : base(message, errors: null, HttpStatusCode.Unauthorized)
    {
    }

    public UnauthorizedException(string message, IEnumerable<string> errors)
        : base(message, errors ?? throw new ArgumentNullException(nameof(errors)), HttpStatusCode.Unauthorized)
    {
    }

    public UnauthorizedException(string message, Exception innerException)
        : base(message, innerException, HttpStatusCode.Unauthorized)
    {
    }
}
