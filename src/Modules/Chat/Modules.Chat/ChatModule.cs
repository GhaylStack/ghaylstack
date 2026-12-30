using Asp.Versioning;
using FluentValidation;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Authorization;
using GhaylStack.Modules.Chat.Contracts.Authorization;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Channels.AddChannelMembers;
using GhaylStack.Modules.Chat.Features.v1.Channels.ArchiveChannel;
using GhaylStack.Modules.Chat.Features.v1.Channels.CreateChannel;
using GhaylStack.Modules.Chat.Features.v1.Channels.DiscoverChannels;
using GhaylStack.Modules.Chat.Features.v1.Channels.FindOrCreateDm;
using GhaylStack.Modules.Chat.Features.v1.Channels.GetChannelById;
using GhaylStack.Modules.Chat.Features.v1.Channels.ListMyChannels;
using GhaylStack.Modules.Chat.Features.v1.Channels.MarkChannelRead;
using GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember;
using GhaylStack.Modules.Chat.Features.v1.Channels.RestoreChannel;
using GhaylStack.Modules.Chat.Features.v1.Channels.UpdateChannel;
using GhaylStack.Modules.Chat.Features.v1.Messages.DeleteMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.GetPinnedMessages;
using GhaylStack.Modules.Chat.Features.v1.Messages.ListChannelMessages;
using GhaylStack.Modules.Chat.Features.v1.Messages.ListMessageReplies;
using GhaylStack.Modules.Chat.Features.v1.Messages.PinMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.UnpinMessage;
using GhaylStack.Modules.Chat.Features.v1.Reactions.AddReaction;
using GhaylStack.Modules.Chat.Features.v1.Reactions.RemoveReaction;
using GhaylStack.Modules.Chat.Features.v1.Search;
using GhaylStack.Modules.Chat.Services;
using GhaylStack.Modules.Files.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Chat;

public sealed class ChatModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(ChatPermissions.All);

        var services = builder.Services;
        services.AddGhaylDbContext<ChatDbContext>();
        services.AddScoped<IDbInitializer, ChatDbInitializer>();
        services.AddHealthChecks()
            .AddDbContextCheck<ChatDbContext>("db:chat", HealthStatus.Unhealthy);

        services.AddValidatorsFromAssemblyContaining<ChatModule>();
        services.AddScoped<IChannelMembershipChecker, ChannelMembershipChecker>();
        services.AddScoped<IUserChannelLookup, UserChannelLookup>();
        services.AddScoped<IMentionResolver, MentionResolver>();
        services.AddScoped<IFileAccessPolicy, ChatChannelFileAccessPolicy>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(1, 0))
            .ReportApiVersions()
            .Build();

        var chat = endpoints.MapGroup("api/v{version:apiVersion}/chat")
            .WithApiVersionSet(versions)
            .WithTags("Chat")
            .RequireAuthorization();

        chat.MapListMyChannelsEndpoint();
        chat.MapDiscoverChannelsEndpoint();
        chat.MapFindOrCreateDmEndpoint();
        chat.MapCreateChannelEndpoint();
        chat.MapGetChannelByIdEndpoint();
        chat.MapUpdateChannelEndpoint();
        chat.MapArchiveChannelEndpoint();
        chat.MapRestoreChannelEndpoint();
        chat.MapAddChannelMembersEndpoint();
        chat.MapRemoveChannelMemberEndpoint();
        chat.MapMarkChannelReadEndpoint();

        chat.MapSearchMessagesEndpoint();
        chat.MapListChannelMessagesEndpoint();
        chat.MapGetPinnedMessagesEndpoint();
        chat.MapListMessageRepliesEndpoint();
        chat.MapSendMessageEndpoint();
        chat.MapEditMessageEndpoint();
        chat.MapDeleteMessageEndpoint();
        chat.MapPinMessageEndpoint();
        chat.MapUnpinMessageEndpoint();

        chat.MapAddReactionEndpoint();
        chat.MapRemoveReactionEndpoint();
    }
}
