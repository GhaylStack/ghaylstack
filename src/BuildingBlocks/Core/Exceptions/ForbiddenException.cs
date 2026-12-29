using System.Net;

namespace GhaylStack.Framework.Core.Exceptions;

public class ForbiddenException : CustomException
{
    public ForbiddenException() : this("Unauthorized access.")
    {
        Localized("Error.ForbiddenAccess");
    }

    public ForbiddenException(string message)
        : base(message, errors: null, HttpStatusCode.Forbidden)
    {
    }

    public ForbiddenException(string message, IEnumerable<string> errors)
        : base(message, errors ?? throw new ArgumentNullException(nameof(errors)), HttpStatusCode.Forbidden)
    {
    }

    public ForbiddenException(string message, Exception innerException)
        : base(message, innerException, HttpStatusCode.Forbidden)
    {
    }
}
