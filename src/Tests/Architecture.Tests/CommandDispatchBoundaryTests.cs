using FluentValidation;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Catalog.Contracts.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.ChangeTenantActivation;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Architecture.Tests;

public sealed partial class CommandDispatchBoundaryTests
{
    private static WebApplicationBuilder PlatformBuilder()
    {
        // Register the production validation stage and exception handler. Never start hosted services.
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Configuration.Sources.Clear();
        builder.AddGhaylPlatform(static options =>
        {
            options.EnableOpenTelemetry = false;
            options.EnableOpenApi = false;
            options.EnableIdempotency = false;
            options.EnableCors = false;
        });
        return builder;
    }

    [Fact]
    public async Task DiscoveredCommandsHaveOneScopedValidatorAndDispatchOnlyAcceptedRequests()
    {
        var builder = PlatformBuilder();
        builder.AddModules(ModuleAssemblyDiscovery.GetModuleAssemblies());
        await using var app = builder.Build();
        await using var first = app.Services.CreateAsyncScope();
        await using var second = app.Services.CreateAsyncScope();
        var probe = new DispatchProbe(builder.Services, first.ServiceProvider, second.ServiceProvider);
        var id = Guid.NewGuid();
        var blank = new string(' ', 65);

        await probe.Check<AssignSubscriptionCommand, Guid>(new(blank, blank), new("tenant", "plan"),
            "TenantId", "TenantId", "PlanKey", "PlanKey");
        await probe.Check<ApproveTopupRequestCommand, Guid>(new(Guid.Empty, null), new(id, null), "Id");
        await probe.Check<ReorderProductImagesCommand, Unit>(new(Guid.Empty, null!), new(id, []),
            "ProductId", "OrderedImageIds");

        await probe.Check<ArchiveChannelCommand, Unit>(new(Guid.Empty), new(id), "ChannelId");
        await probe.Check<MarkChannelReadCommand, Unit>(new(Guid.Empty, Guid.Empty), new(id, id),
            "ChannelId", "MessageId");
        await probe.Check<RemoveChannelMemberCommand, Unit>(new(Guid.Empty, blank), new(id, "member"),
            "ChannelId", "UserId", "UserId");
        await probe.Check<RestoreChannelCommand, Unit>(new(Guid.Empty), new(id), "ChannelId");
        await probe.Check<DeleteMessageCommand, Unit>(new(Guid.Empty), new(id), "MessageId");
        await probe.Check<EditMessageCommand, Unit>(new(Guid.Empty, new string(' ', 32_769)), new(id, "body"),
            "MessageId", "Body", "Body");
        await probe.Check<PinMessageCommand, Unit>(new(Guid.Empty), new(id), "MessageId");
        await probe.Check<UnpinMessageCommand, Unit>(new(Guid.Empty), new(id), "MessageId");

        await probe.Check<DeleteFileCommand, Unit>(new(Guid.Empty), new(id), "FileAssetId");
        await probe.Check<FinalizeUploadCommand, FileAssetDto>(new(Guid.Empty), new(id), "FileAssetId");
        await probe.Check<RestoreFileCommand, Unit>(new(Guid.Empty), new(id), "FileAssetId");
        await probe.Check<UpdatePermissionsCommand, string>(new() { Permissions = null! }, new() { RoleId = "role" },
            "RoleId", "Permissions");
        await probe.Check<DisableTwoFactorCommand, bool>(new(" "), new("x"), "CurrentPassword");
        await probe.Check<ForgotPasswordCommand, string>(new() { Email = "invalid" }, new() { Email = "a@b" }, "Email");
        await probe.Check<ChangeTenantActivationCommand, TenantLifecycleResultDto>(new(" ", true), new("tenant", false),
            "TenantId");
        await probe.Check<MarkNotificationReadCommand, Unit>(new(Guid.Empty), new(id), "NotificationId");
        await probe.Check<AddTicketCommentCommand, Guid>(new(id, " "), new(Guid.Empty, "body"), "Body");
        await probe.Check<CloseTicketCommand, Guid>(new(Guid.Empty), new(id), "TicketId");
        await probe.Check<DeleteTicketCommand, Unit>(new(Guid.Empty), new(id), "TicketId");
    }

    private sealed class DispatchProbe(IServiceCollection services, IServiceProvider first, IServiceProvider second)
    {
        public async Task Check<TCommand, TResponse>(TCommand rejected, TCommand accepted, params string[] fields)
            where TCommand : class, ICommand<TResponse>
        {
            var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IValidator<TCommand>));
            Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
            var validator = Assert.Single(first.GetServices<IValidator<TCommand>>());
            Assert.Same(validator, first.GetRequiredService<IValidator<TCommand>>());
            Assert.NotSame(validator, Assert.Single(second.GetServices<IValidator<TCommand>>()));
            var type = validator.GetType();
            Assert.Equal(typeof(TCommand).Name + "Validator", type.Name);
            Assert.Equal(typeof(TCommand) != typeof(ChangeTenantActivationCommand), type.IsPublic);
            Assert.Equal(type.Assembly.GetName().Name + ".Contracts", typeof(TCommand).Assembly.GetName().Name);

            var stage = Assert.Single(first.GetServices<IPipelineBehavior<TCommand, TResponse>>());
            using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            var calls = 0;
            ValueTask<TResponse> Next(TCommand message, CancellationToken token)
            {
                calls++;
                Assert.Same(accepted, message);
                Assert.Equal(source.Token, token);
                return ValueTask.FromResult(default(TResponse)!);
            }

            async Task Dispatch(TCommand command, CancellationToken token)
            {
                await stage.Handle(command, Next, token);
            }

            using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(source.Token);
            await cancelled.CancelAsync();
            foreach (var command in new[] { accepted, rejected })
            {
                var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    () => Dispatch(command, cancelled.Token));
                Assert.Equal(cancelled.Token, cancellation.CancellationToken);
            }
            var failure = await Assert.ThrowsAsync<ValidationException>(() => Dispatch(rejected, source.Token));
            Assert.Equal(fields, failure.Errors.Select(error => error.PropertyName));
            Assert.Equal(0, calls);
            await Dispatch(accepted, source.Token);
            Assert.Equal(1, calls);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActivationPreservesEarlierValidatorsAndRegistersItsInternalImplementationOnce(bool alreadyRegistered)
    {
        var builder = PlatformBuilder();
        var module = typeof(MultitenancyModule);
        var implementation = module.Assembly.GetType(
            $"{module.Namespace}.Features.v1.ChangeTenantActivation.ChangeTenantActivationCommandValidator",
            throwOnError: true)!;
        var earlier = new InlineValidator<ChangeTenantActivationCommand>();
        earlier.RuleFor(command => command.IsActive).Equal(false).WithErrorCode("earlier");
        builder.Services.AddSingleton<IValidator<ChangeTenantActivationCommand>>(earlier);
        if (alreadyRegistered)
        {
            builder.Services.AddScoped(typeof(IValidator<ChangeTenantActivationCommand>), implementation);
        }

        // Exercise the module's explicit registration independently of public assembly scanning.
        new MultitenancyModule().ConfigureServices(builder);
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Assert.Collection(services.GetServices<IValidator<ChangeTenantActivationCommand>>(),
            first => Assert.Same(earlier, first),
            second => Assert.IsType(implementation, second));
        var stage = Assert.Single(
            services.GetServices<IPipelineBehavior<ChangeTenantActivationCommand, TenantLifecycleResultDto>>());
        var error = await Assert.ThrowsAsync<ValidationException>(() =>
            stage.Handle(new(" ", true), static (_, _) => throw new InvalidOperationException("Unexpected dispatch"),
                TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(new[] { "earlier", "NotEmptyValidator" }, error.Errors.Select(failure => failure.ErrorCode));
    }
}
