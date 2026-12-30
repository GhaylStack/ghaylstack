using FluentValidation;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;

namespace GhaylStack.Modules.Notifications.Features.v1.ListNotifications;

public sealed class ListNotificationsQueryValidator : AbstractValidator<ListNotificationsQuery>
{
    public ListNotificationsQueryValidator()
    {
        const int maximumPageSize = 200;

        RuleFor(static query => query.Page).GreaterThanOrEqualTo(1);
        RuleFor(static query => query.PageSize).InclusiveBetween(1, maximumPageSize);
    }
}
