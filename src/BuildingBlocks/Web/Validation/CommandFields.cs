#nullable enable

using System;
using System.Linq.Expressions;
using FluentValidation;

namespace GhaylStack.Framework.Web.Validation;

public static class CommandFields
{
    public static void RequireId<TCommand>(
        AbstractValidator<TCommand> validator,
        Expression<Func<TCommand, Guid>> property)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(property);

        validator.RuleFor(property).NotEmpty();
    }

    public static void RequireText<TCommand>(
        AbstractValidator<TCommand> validator,
        Expression<Func<TCommand, string?>> property,
        int? maximumLength = null)
    {
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(property);

        if (maximumLength is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumLength));
        }

        var required = validator.RuleFor(property).NotEmpty();
        if (maximumLength is int limit)
        {
            required.MaximumLength(limit);
        }
    }
}
