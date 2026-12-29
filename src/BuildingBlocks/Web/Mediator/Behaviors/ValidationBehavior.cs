using FluentValidation;
using FluentValidation.Results;
using Mediator;

namespace GhaylStack.Framework.Web.Mediator.Behaviors;

/// <summary>Validates a message before any downstream handler can act on it.</summary>
public sealed class ValidationBehavior<TMessage, TResponse> : IPipelineBehavior<TMessage, TResponse>
    where TMessage : IMessage
{
    private readonly IValidator<TMessage>[] _validators;

    public ValidationBehavior(IEnumerable<IValidator<TMessage>> validators)
    {
        ArgumentNullException.ThrowIfNull(validators);
        _validators = validators.ToArray();
    }

    public ValueTask<TResponse> Handle(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);

        return _validators.Length == 0
            ? next(message, cancellationToken)
            : ValidateAndDispatchAsync(message, next, cancellationToken);
    }

    private async ValueTask<TResponse> ValidateAndDispatchAsync(
        TMessage message,
        MessageHandlerDelegate<TMessage, TResponse> next,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        List<ValidationFailure>? failures = null;

        // Validators can share scoped services. Await each one before using the next.
        foreach (var validator in _validators)
        {
            // Passing the instance lets FluentValidation create a separate context for each registration.
            var result = await validator.ValidateAsync(message, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (result.IsValid)
            {
                continue;
            }

            if (_validators.Length == 1)
            {
                throw new ValidationException(result.Errors);
            }

            (failures ??= []).AddRange(result.Errors);
        }

        if (failures is not null)
        {
            throw new ValidationException(failures);
        }

        return await next(message, cancellationToken).ConfigureAwait(false);
    }
}
