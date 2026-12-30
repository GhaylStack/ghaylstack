using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Contracts.Events;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Domain;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

[SuppressMessage("Naming", "CA1711", Justification = "The existing integration event handler contract requires this type name.")]
public sealed class MentionedInChannelIntegrationEventHandler : IIntegrationEventHandler<MentionedInChannelIntegrationEvent>
{
    private const string MentionType = "chat.mention";
    private static readonly Action<ILogger, string, Exception?> DeliveryWarning = LoggerMessage.Define<string>(
        LogLevel.Warning, new EventId(1, "MentionDelivery"), "A saved mention could not be delivered over {Transport}.");

    private readonly NotificationsDbContext _db;
    private readonly IHubContext<AppHub> _hub;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
    private readonly ILogger<MentionedInChannelIntegrationEventHandler> _logger;
    private readonly IMobileNotificationDelivery? _push;
    private readonly IChannelMembershipChecker? _membership;

    public MentionedInChannelIntegrationEventHandler(
        NotificationsDbContext db,
        IHubContext<AppHub> hub,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
        ILogger<MentionedInChannelIntegrationEventHandler> logger,
        IMobileNotificationDelivery? push = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _tenantAccessor = tenantAccessor ?? throw new ArgumentNullException(nameof(tenantAccessor));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _push = push;
    }

    public MentionedInChannelIntegrationEventHandler(
        NotificationsDbContext db,
        IHubContext<AppHub> hub,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
        IChannelMembershipChecker membership,
        ILogger<MentionedInChannelIntegrationEventHandler> logger,
        IMobileNotificationDelivery? push = null)
        : this(db, hub, tenantAccessor, logger, push)
    {
        _membership = membership ?? throw new ArgumentNullException(nameof(membership));
    }

    public async Task HandleAsync(MentionedInChannelIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();
        var tenant = RequireTenant(@event.TenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(@event.MentionedUserId);
        if (@event.Id == Guid.Empty || @event.ChannelId == Guid.Empty || @event.MessageId == Guid.Empty)
        {
            throw new ArgumentException(Arabic ? "معرّف الإشارة غير صالح." : "Invalid mention identity.", nameof(@event));
        }

        if (!await MayReceiveAsync(@event, ct).ConfigureAwait(false) ||
            await AlreadySavedAsync(@event, ct).ConfigureAwait(false))
        {
            return;
        }

        var notice = CreateNotice(@event);
        RequireTenant(tenant);
        if (!await SaveAsync(@event, notice, ct).ConfigureAwait(false))
        {
            return;
        }

        // The inbox is durable. A transport failure must not cause a second insert or duplicate fanout.
        if (await MayReceiveAsync(@event, ct).ConfigureAwait(false))
        {
            await AttemptAsync("SignalR", () => _hub.Clients.Group(RealtimeGroups.User(tenant, notice.UserId))
                .SendAsync("NotificationCreated", new
                {
                    notice.Id,
                    notice.Type,
                    notice.Title,
                    notice.Body,
                    notice.Link,
                    notice.Source,
                    notice.CreatedAtUtc
                }, ct), ct).ConfigureAwait(false);
        }

        if (_push is not null && await MayReceiveAsync(@event, ct).ConfigureAwait(false))
        {
            await AttemptAsync("mobile", () => _push.NotifyAsync(tenant, notice.UserId, ct), ct).ConfigureAwait(false);
        }
    }

    private string RequireTenant(string? tenantId)
    {
        var tenant = _tenantAccessor.MultiTenantContext.TenantInfo;
        if (string.IsNullOrWhiteSpace(tenantId) || tenant is null || !tenant.IsActive ||
            tenant.ValidUpto <= DateTime.UtcNow ||
            !string.Equals(tenant.Id, tenantId, StringComparison.Ordinal) ||
            !string.Equals(_db.TenantInfo?.Id, tenantId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(Arabic ? "تعذّر التحقق من المستأجر." : "The tenant could not be verified.");
        }

        return tenantId;
    }

    private async ValueTask<bool> MayReceiveAsync(MentionedInChannelIntegrationEvent mention, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        RequireTenant(mention.TenantId);
        if (_membership is null)
        {
            throw new InvalidOperationException(Arabic ? "تعذّر التحقق من عضوية القناة." : "Channel membership cannot be verified.");
        }

        var allowed = await _membership.IsMemberAsync(mention.ChannelId, mention.MentionedUserId, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        RequireTenant(mention.TenantId);
        return allowed;
    }

    private Task<bool> AlreadySavedAsync(MentionedInChannelIntegrationEvent mention, CancellationToken ct) =>
        _db.Notifications.AnyAsync(n => n.Id == mention.Id && n.UserId == mention.MentionedUserId && n.Type == MentionType, ct);

    private async Task<bool> SaveAsync(MentionedInChannelIntegrationEvent mention, Notification notice, CancellationToken ct)
    {
        _db.Notifications.Add(notice);
        try
        {
            return await _db.SaveChangesAsync(ct).ConfigureAwait(false) > 0;
        }
        catch (DbUpdateException)
        {
            // Another consumer may have won the race on the stable event ID.
            _db.Entry(notice).State = EntityState.Detached;
            if (await AlreadySavedAsync(mention, ct).ConfigureAwait(false))
            {
                return false;
            }

            throw;
        }
    }

    private async Task AttemptAsync(string transport, Func<Task> send, CancellationToken ct)
    {
        try
        {
            await send().ConfigureAwait(false);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            DeliveryWarning(_logger, transport, null);
        }

        ct.ThrowIfCancellationRequested();
    }

    private static Notification CreateNotice(MentionedInChannelIntegrationEvent mention) =>
        Notification.Create(
            mention.MentionedUserId,
            MentionType,
            Title(mention.ChannelName),
            mention.BodyPreview,
            $"/chat/{mention.ChannelId:D}?messageId={mention.MessageId:D}",
            mention.Source,
            new
            {
                channelId = mention.ChannelId,
                channelName = mention.ChannelName,
                messageId = mention.MessageId,
                authorUserId = mention.AuthorUserId
            },
            mention.Id);

    private static string Title(string? channelName)
    {
        if (string.IsNullOrWhiteSpace(channelName))
        {
            return Arabic ? "تمت الإشارة إليك في محادثة" : "You were mentioned in a conversation";
        }

        return Arabic ? $"تمت الإشارة إليك في #{channelName}" : $"You were mentioned in #{channelName}";
    }

    private static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
}
