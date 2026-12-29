using FluentValidation;
using GhaylStack.Modules.Auditing.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Auditing.Features.v1;

internal static class AuditPeriodRules
{
    private const int MaximumDays = 90;
    private static readonly TimeSpan MaximumSpan = TimeSpan.FromDays(MaximumDays);

    internal static void CheckPeriod<T>(
        this AbstractValidator<T> query,
        IStringLocalizer<AuditingResources> messages,
        Func<T, (DateTime? From, DateTime? To)> period,
        string? windowError = null)
    {
        query.RuleFor(request => request)
            .Must(request => IsOrdered(period(request)))
            .WithMessage(_ => messages["Validation.DateRangeOrder"]);

        if (windowError is not null)
        {
            query.RuleFor(request => request)
                .Must(request => WithinWindow(period(request)))
                .WithMessage(_ => messages[windowError, MaximumDays]);
        }
    }

    // A single bound is an open interval. Only a complete interval can violate either rule.
    private static bool IsOrdered((DateTime? From, DateTime? To) period) =>
        period is not (DateTime start, DateTime end) || start <= end;

    private static bool WithinWindow((DateTime? From, DateTime? To) period) =>
        period is not (DateTime start, DateTime end) || end - start <= MaximumSpan;
}
