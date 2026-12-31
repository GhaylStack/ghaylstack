using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;
using GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;
using GhaylStack.Modules.Billing.Localization;
using GhaylStack.Modules.Billing.Services;
using NSubstitute;

namespace Billing.Tests.Acceptance;

public sealed class BillingOperatorContractTests
{
    private readonly IBillingService _service = Substitute.For<IBillingService>();
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants
        = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();

    private void SelectTenant(string? id)
    {
        AppTenantInfo? tenant = id is null ? null : new AppTenantInfo(id, id);
        _tenants.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
    }

    [Theory]
    [InlineData("branch-a")]
    [InlineData("ROOT")]
    [InlineData("root ")]
    public async Task Cross_tenant_invoice_generation_requires_the_exact_operator_scope(string tenant)
    {
        SelectTenant(tenant);
        var denied = new GenerateInvoicesCommandHandler(_service, _tenants)
            .Handle(new GenerateInvoicesCommand(2026, 1), new CancellationToken(canceled: true));
        var error = await Assert.ThrowsAsync<ForbiddenException>(denied.AsTask);
        error.MessageKey.ShouldBe("Billing.OnlyRootOperatorMayGenerateInvoices");
        error.ResourceSource.ShouldBe(typeof(BillingResources));
        error.Message.ShouldBe("Only the root operator may generate invoices across tenants.");
        _service.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_missing_context_and_a_missing_request_are_distinct_failures()
    {
        SelectTenant(null);
        var handler = new GenerateInvoicesCommandHandler(_service, _tenants);
        var token = TestContext.Current.CancellationToken;
        var absent = handler.Handle(null!, token);
        (await Assert.ThrowsAsync<ArgumentNullException>(absent.AsTask)).ParamName.ShouldBe("command");

        var pending = handler.Handle(new GenerateInvoicesCommand(2025, 12), token);
        (await Assert.ThrowsAsync<UnauthorizedException>(pending.AsTask)).MessageKey
            .ShouldBe("Error.TenantContextRequired");
        _service.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(2025, 12)]
    [InlineData(1999, 13)]
    public async Task The_validated_period_belongs_to_the_caller_and_scope_is_resolved_per_request(int year, int month)
    {
        SelectTenant("department");
        var handler = new GenerateInvoicesCommandHandler(_service, _tenants);
        var command = new GenerateInvoicesCommand(year, month);
        var token = TestContext.Current.CancellationToken;
        var outstanding = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        _service.GenerateInvoicesForAllTenantsAsync(year, month, token).Returns(outstanding.Task);

        async Task<int> Invoke() => await handler.Handle(command, token).ConfigureAwait(true);

        SelectTenant(MultitenancyConstants.Root.Id);
        var result = Invoke();
        result.IsCompleted.ShouldBeFalse();
        outstanding.SetResult(7);
        (await result.WaitAsync(token)).ShouldBe(7);
        await _service.Received(1).GenerateInvoicesForAllTenantsAsync(year, month, token);

        SelectTenant("department");
        await Assert.ThrowsAsync<ForbiddenException>(Invoke);
        _service.ReceivedCalls().Count().ShouldBe(1);
    }

    [Fact]
    public async Task A_fault_at_the_invoice_writer_is_not_retried_or_converted_to_a_count()
    {
        var token = TestContext.Current.CancellationToken;
        var failure = new InvalidOperationException("test write interrupted");
        SelectTenant(MultitenancyConstants.Root.Id);
        _service.GenerateInvoicesForAllTenantsAsync(2025, 8, token).Returns(Task.FromException<int>(failure));
        var fault = new GenerateInvoicesCommandHandler(_service, _tenants)
            .Handle(new GenerateInvoicesCommand(2025, 8), token);
        (await Assert.ThrowsAsync<InvalidOperationException>(fault.AsTask)).ShouldBeSameAs(failure);
        _service.ReceivedCalls().Count().ShouldBe(1);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", " ")]
    [InlineData("\t", null)]
    public void Assignment_reports_both_empty_fields_in_wire_order(string? tenant, string? plan)
    {
        var report = new AssignSubscriptionCommandValidator().Validate(new AssignSubscriptionCommand(tenant!, plan!));
        report.Errors.Select(e => e.PropertyName).ShouldBe(new[] { "TenantId", "PlanKey" });
        report.Errors.Select(e => e.ErrorCode).ShouldBe(new[] { "NotEmptyValidator", "NotEmptyValidator" });
    }

    [Fact]
    public void Assignment_validates_original_text_without_normalization_or_cross_field_cascade()
    {
        var rules = new AssignSubscriptionCommandValidator();
        string boundary = new string('x', 62) + "\U0001F331";
        rules.Validate(new AssignSubscriptionCommand(boundary, boundary)).IsValid.ShouldBeTrue();
        var report = rules.Validate(new AssignSubscriptionCommand(new string(' ', 65), boundary + " "));
        report.Errors.Select(e => (e.PropertyName, e.ErrorCode)).ShouldBe(new[]
        {
            ("TenantId", "NotEmptyValidator"),
            ("TenantId", "MaximumLengthValidator"),
            ("PlanKey", "MaximumLengthValidator")
        });
    }
}
