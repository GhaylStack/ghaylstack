using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Chat.Features.v1.Search
{
    public static class SearchMessagesEndpoint
    {
        internal static RouteHandlerBuilder MapSearchMessagesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/search",
                static (
                    string q,
                    Guid? channelId,
                    int? page,
                    int? pageSize,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new SearchMessagesQuery(q ?? "", channelId, page ?? 1, pageSize ?? 50);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(ChatPermissions.Channels.View)
                .DescribeOperation(
                    "SearchMessages",
                    "Full-text message search scoped to channels the caller is a member of");
    }
}
