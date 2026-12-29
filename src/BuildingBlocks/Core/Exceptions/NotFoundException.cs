using System.Net;

namespace GhaylStack.Framework.Core.Exceptions;

public class NotFoundException : CustomException
{
    public NotFoundException() : this("Resource not found.")
    {
    }

    public NotFoundException(string message)
        : base(message, errors: null, HttpStatusCode.NotFound)
    {
    }

    public NotFoundException(string message, IEnumerable<string> errors)
        : base(message, errors ?? throw new ArgumentNullException(nameof(errors)), HttpStatusCode.NotFound)
    {
    }

    public NotFoundException(string message, Exception innerException)
        : base(message, innerException, HttpStatusCode.NotFound)
    {
    }
}
