using FluentValidation;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;
using GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Features.v1.Channels.ArchiveChannel;
using GhaylStack.Modules.Chat.Features.v1.Channels.MarkChannelRead;
using GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember;
using GhaylStack.Modules.Chat.Features.v1.Channels.RestoreChannel;
using GhaylStack.Modules.Chat.Features.v1.Messages.DeleteMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.EditMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.PinMessage;
using GhaylStack.Modules.Chat.Features.v1.Messages.UnpinMessage;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Features.v1.DeleteFile;
using GhaylStack.Modules.Files.Features.v1.FinalizeUpload;
using GhaylStack.Modules.Files.Features.v1.RestoreFile;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Features.v1.MarkNotificationRead;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.CloseTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.DeleteTicket;
using Xunit;

namespace Architecture.Tests;

public sealed partial class CommandValidationTests
{
    private static readonly Guid Key = new("00000000-0000-0000-0000-000000000001");
    private static readonly Field Channel = new("ChannelId", "Channel Id");
    private static readonly Field Message = new("MessageId", "Message Id");
    private static readonly Field Asset = new("FileAssetId", "File Asset Id");
    private static readonly Field Ticket = new("TicketId", "Ticket Id");

    [Fact]
    public async Task AssignSubscription()
    {
        var validator = new AssignSubscriptionCommandValidator();
        var tenant = Limited("TenantId", "Tenant Id", 64);
        var plan = Limited("PlanKey", "Plan Key", 64);
        string spaces = new(' ', 65);
        await Contract(validator, new AssignSubscriptionCommand(spaces, spaces),
            new AssignSubscriptionCommand(" Tenant ", " Plan "),
            tenant.Missing, tenant.Invalid, plan.Missing, plan.Invalid).ConfigureAwait(true);
        await CheckText(validator, s => new AssignSubscriptionCommand(s, "P"), tenant).ConfigureAwait(true);
        await CheckText(validator, s => new AssignSubscriptionCommand("T", s), plan).ConfigureAwait(true);
    }

    [Fact]
    public Task ApproveTopupRequest() => Contract(new ApproveTopupRequestCommandValidator(),
        new ApproveTopupRequestCommand(Guid.Empty, null),
        new ApproveTopupRequestCommand(Key, new string('x', 100_000)),
        new Field("Id", "Id").Missing);

    [Fact]
    public async Task ReorderProductImages()
    {
        var validator = new ReorderProductImagesCommandValidator();
        var product = new Field("ProductId", "Product Id");
        var images = new Field("OrderedImageIds", "Ordered Image Ids", Present);
        var ids = new List<Guid>();
        var request = new ReorderProductImagesCommand(Key, ids);
        await Contract(validator, new ReorderProductImagesCommand(Guid.Empty, null!), request,
            product.Missing, images.Missing).ConfigureAwait(true);
        await Check(validator, new ReorderProductImagesCommand(Key, null!), images.Missing).ConfigureAwait(true);
        ids.AddRange([Key, Guid.Empty, Key]);
        await Check(validator, request).ConfigureAwait(true);
        Assert.Same(ids, request.OrderedImageIds);
        Assert.Equal(new[] { Key, Guid.Empty, Key }, ids);
    }

    [Fact]
    public Task ArchiveChannel() => Contract(new ArchiveChannelCommandValidator(),
        new ArchiveChannelCommand(Guid.Empty), new ArchiveChannelCommand(Key), Channel.Missing);

    [Fact]
    public async Task MarkChannelRead()
    {
        var validator = new MarkChannelReadCommandValidator();
        await Contract(validator, new MarkChannelReadCommand(Guid.Empty, Guid.Empty),
            new MarkChannelReadCommand(Key, Key), Channel.Missing, Message.Missing).ConfigureAwait(true);
        await Check(validator, new MarkChannelReadCommand(Guid.Empty, Key), Channel.Missing).ConfigureAwait(true);
        await Check(validator, new MarkChannelReadCommand(Key, Guid.Empty), Message.Missing).ConfigureAwait(true);
        await Check(validator, new MarkChannelReadCommand(Key, Guid.NewGuid())).ConfigureAwait(true);
    }

    [Fact]
    public async Task RemoveChannelMember()
    {
        var validator = new RemoveChannelMemberCommandValidator();
        var user = Limited("UserId", "User Id", 64);
        await Contract(validator, new RemoveChannelMemberCommand(Guid.Empty, new string(' ', 65)),
            new RemoveChannelMemberCommand(Key, "U"), Channel.Missing, user.Missing, user.Invalid).ConfigureAwait(true);
        await CheckText(validator, s => new RemoveChannelMemberCommand(Key, s), user).ConfigureAwait(true);
    }

    [Fact]
    public Task RestoreChannel() => Contract(new RestoreChannelCommandValidator(),
        new RestoreChannelCommand(Guid.Empty), new RestoreChannelCommand(Key), Channel.Missing);

    [Fact]
    public Task DeleteMessage() => Contract(new DeleteMessageCommandValidator(),
        new DeleteMessageCommand(Guid.Empty), new DeleteMessageCommand(Key), Message.Missing);

    [Fact]
    public async Task EditMessage()
    {
        var validator = new EditMessageCommandValidator();
        var body = Limited("Body", "Body", 32_768);
        await Contract(validator, new EditMessageCommand(Guid.Empty, new string(' ', 32_769)),
            new EditMessageCommand(Key, "B"), Message.Missing, body.Missing, body.Invalid).ConfigureAwait(true);
        await CheckText(validator, s => new EditMessageCommand(Key, s), body).ConfigureAwait(true);
    }

    [Fact]
    public Task PinMessage() => Contract(new PinMessageCommandValidator(),
        new PinMessageCommand(Guid.Empty), new PinMessageCommand(Key), Message.Missing);

    [Fact]
    public Task UnpinMessage() => Contract(new UnpinMessageCommandValidator(),
        new UnpinMessageCommand(Guid.Empty), new UnpinMessageCommand(Key), Message.Missing);

    [Fact]
    public Task DeleteFile() => Contract(new DeleteFileCommandValidator(),
        new DeleteFileCommand(Guid.Empty), new DeleteFileCommand(Key), Asset.Missing);

    [Fact]
    public Task FinalizeUpload() => Contract(new FinalizeUploadCommandValidator(),
        new FinalizeUploadCommand(Guid.Empty), new FinalizeUploadCommand(Key), Asset.Missing);

    [Fact]
    public Task RestoreFile() => Contract(new RestoreFileCommandValidator(),
        new RestoreFileCommand(Guid.Empty), new RestoreFileCommand(Key), Asset.Missing);

    [Fact]
    public async Task UpdatePermissions()
    {
        var validator = new UpdatePermissionsCommandValidator();
        var role = new Field("RoleId", "Role Id");
        var permissions = new Field("Permissions", "Permissions", Present);
        var request = new UpdatePermissionsCommand { RoleId = " Reader " };
        await Contract(validator, new UpdatePermissionsCommand { RoleId = " ", Permissions = null! },
            request, role.Missing, permissions.Missing).ConfigureAwait(true);
        await Check(validator, new UpdatePermissionsCommand(), role.Missing).ConfigureAwait(true);
        await CheckText(validator, s => new UpdatePermissionsCommand { RoleId = s }, role).ConfigureAwait(true);
        var items = request.Permissions;
        items.AddRange(["Unknown", " ", null!, "Unknown"]);
        await Check(validator, request).ConfigureAwait(true);
        Assert.Same(items, request.Permissions);
        Assert.Equal(new[] { "Unknown", " ", null!, "Unknown" }, items);
    }

    [Fact]
    public async Task DisableTwoFactor()
    {
        var validator = new DisableTwoFactorCommandValidator();
        var password = new Field("CurrentPassword", "Current Password");
        await Contract(validator, new DisableTwoFactorCommand(" "), new DisableTwoFactorCommand("x"),
            password.Missing).ConfigureAwait(true);
        await CheckText(validator, s => new DisableTwoFactorCommand(s), password).ConfigureAwait(true);
    }

    [Fact]
    public async Task ForgotPassword()
    {
        var validator = new ForgotPasswordCommandValidator();
        var email = new Field("Email", "Email", Required, "EmailValidator");
        var request = new ForgotPasswordCommand();
        await Contract(validator, request, new ForgotPasswordCommand { Email = "a@b" },
            email.Missing).ConfigureAwait(true);

        var native = new InlineValidator<ForgotPasswordCommand>();
        native.RuleFor(x => x.Email).EmailAddress();
        foreach (string blank in new[] { string.Empty, MixedWhitespace })
        {
            request.Email = blank;
            await Check(validator, request, email.Missing).ConfigureAwait(true);
        }
        foreach (string malformed in new[] { "absent", "@b", "a@", "a@b@c", "\u200D" })
        {
            request.Email = malformed;
            await Check(validator, request, email.Invalid).ConfigureAwait(true);
        }
        await CheckCultures(validator, request, [email.Invalid]).ConfigureAwait(true);
        foreach (string address in new[] { "a@b", " a@b ", "a b@c d", " @ " })
        {
            request.Email = address;
            Assert.True(ValidateSynchronously(native, request).IsValid);
            await Check(validator, request).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ChangeTenantActivation()
    {
        var module = typeof(MultitenancyModule);
        var type = module.Assembly.GetType(
            $"{module.Namespace}.Features.v1.ChangeTenantActivation.ChangeTenantActivationCommandValidator",
            throwOnError: true)!;
        var validator = Assert.IsAssignableFrom<AbstractValidator<ChangeTenantActivationCommand>>(
            Activator.CreateInstance(type));
        var tenant = new Field("TenantId", "Tenant Id");
        await Contract(validator, new ChangeTenantActivationCommand(" ", false),
            new ChangeTenantActivationCommand(new string('t', 65), true), tenant.Missing).ConfigureAwait(true);
        await CheckText(validator, s => new ChangeTenantActivationCommand(s, false), tenant).ConfigureAwait(true);
    }

    [Fact]
    public Task MarkNotificationRead() => Contract(new MarkNotificationReadCommandValidator(),
        new MarkNotificationReadCommand(Guid.Empty), new MarkNotificationReadCommand(Key),
        new Field("NotificationId", "Notification Id").Missing);

    [Fact]
    public async Task AddTicketComment()
    {
        var validator = new AddTicketCommentCommandValidator();
        var body = Limited("Body", "Body", 8_192);
        await Contract(validator, new AddTicketCommentCommand(Guid.Empty, new string(' ', 8_193)),
            new AddTicketCommentCommand(Guid.Empty, "B"), body.Missing, body.Invalid).ConfigureAwait(true);
        await CheckText(validator, s => new AddTicketCommentCommand(Key, s), body).ConfigureAwait(true);
    }

    [Fact]
    public Task CloseTicket() => Contract(new CloseTicketCommandValidator(),
        new CloseTicketCommand(Guid.Empty), new CloseTicketCommand(Key), Ticket.Missing);

    [Fact]
    public Task DeleteTicket() => Contract(new DeleteTicketCommandValidator(),
        new DeleteTicketCommand(Guid.Empty), new DeleteTicketCommand(Key), Ticket.Missing);
}
