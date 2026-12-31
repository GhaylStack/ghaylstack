using FluentValidation;

namespace GhaylStack.Modules.Identity.Features.v1;

internal static class RequiredEmailPolicy
{
    internal static void Apply<T>(IRuleBuilder<T, string?> email)
    {
        email.NotEmpty().EmailAddress();
    }
}
