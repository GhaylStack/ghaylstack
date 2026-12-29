using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Security.Cryptography;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Webhooks.Contracts.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.Dtos;
using GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Localization;
using GhaylStack.Modules.Webhooks.Services;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Xunit;

namespace GhaylStack.Webhooks.Tests;

public sealed class WebhookBoundaryContractTests
{
    [Fact]
    public void PermissionsAreOrderedAndOnlyViewIsBasic()
    {
        var permissions = WebhooksPermissions.All;
        Assert.Equal(["View", "Create", "Delete", "Test"], permissions.Select(permission => permission.Action));
        Assert.Equal(WebhooksPermissions.Subscriptions.View, Assert.Single(permissions, permission => permission.IsBasic).Name);
        foreach (var permission in permissions)
        {
            Assert.Equal($"Permissions.Webhooks.{permission.Action}", permission.Name);
            Assert.Equal($"{permission.Action} Webhooks", permission.Description);
            Assert.False(permission.IsRoot);
        }
    }

    [Fact]
    public void SubscriptionPreservesOrderAndTrimsTokensWhenMatching()
    {
        var subscription = WebhookSubscription.Create("https://events.example.invalid",
            [" InvoicePaid ", "", "   ", "OrderCreated"], null);
        Assert.Equal(7, subscription.Id.Version);
        Assert.Equal(DateTimeKind.Utc, subscription.CreatedAtUtc.Kind);
        Assert.Equal(["InvoicePaid", "OrderCreated"], subscription.GetEvents());
        Assert.True(subscription.MatchesEvent("invoicepaid"));
        Assert.False(subscription.MatchesEvent("Invoice"));
        Assert.True(subscription.IsActive);
        subscription.Deactivate();
        Assert.False(subscription.IsActive);
        Assert.True(WebhookSubscription.Create(subscription.Url, [" * "], null).MatchesEvent("Other"));
        Assert.Throws<ArgumentNullException>(() => WebhookSubscription.Create(null!, [], null));
        Assert.Throws<ArgumentNullException>(() => WebhookSubscription.Create(subscription.Url, null!, null));
    }

    [Fact]
    public void ContractAndDiagnosticsExcludeSensitiveFields()
    {
        var value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var command = new CreateWebhookSubscriptionCommand($"https://example.invalid/?key={value}", ["*"], value);
        Assert.DoesNotContain(value, command.ToString(), StringComparison.Ordinal);
        var responseProperties = typeof(WebhookSubscriptionDto).GetProperties().Concat(typeof(WebhookDeliveryDto).GetProperties());
        Assert.DoesNotContain(responseProperties, property => property.Name is "Secret" or "ProtectedSecret" or "PayloadJson");
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 100, true)]
    [InlineData(0, 10, false)]
    [InlineData(-1, 10, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 101, false)]
    public void BothPagesValidateBoundsAndRequireSubscriptionScope(int page, int size, bool valid)
    {
        var subscriptions = new GetWebhookSubscriptionsQueryValidator();
        var deliveries = new GetWebhookDeliveriesQueryValidator();
        Assert.Equal(valid, subscriptions.Validate(new GetWebhookSubscriptionsQuery(page, size)).IsValid);
        Assert.Equal(valid, deliveries.Validate(new GetWebhookDeliveriesQuery(Guid.NewGuid(), page, size)).IsValid);
        Assert.False(deliveries.Validate(new GetWebhookDeliveriesQuery(Guid.Empty)).IsValid);
    }

    [Fact]
    public void RegistrationChecksSchemeDestinationAndStorageBudget()
    {
        using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var rules = new CreateWebhookSubscriptionCommandValidator(
            services.GetRequiredService<IStringLocalizer<WebhooksResources>>());

        Assert.False(Valid("file:///etc", ["Created"]));
        Assert.False(Valid("/relative", ["Created"]));
        Assert.False(Valid("https://internal.localhost/callback", ["Created"]));
        Assert.False(Valid("http://[::ffff:127.0.0.1]", ["Created"]));
        Assert.False(Valid("https://example.invalid", []));
        Assert.False(Valid("https://example.invalid", [" "]));
        Assert.False(Valid("https://example.invalid", [new string('x', 4096), "y"]));
        Assert.False(Valid("https://example.invalid/" + new string('x', 2048), ["*"]));
        Assert.True(Valid("https://example.invalid", ["*"]));
        Assert.True(Valid("http://example.invalid/events", ["Created", "Updated"]));

        bool Valid(string url, string[] events) =>
            rules.Validate(new CreateWebhookSubscriptionCommand(url, events, null)).IsValid;
    }

    [Theory]
    [InlineData("Validation.WebhookUrlInvalid")]
    [InlineData("Validation.WebhookUrlBlockedTarget")]
    [InlineData("Validation.WebhookEventsRequired")]
    [InlineData("Webhooks.SubscriptionNotFound")]
    public void MessagesHaveArabicAndEnglishWithCultureFallback(string key)
    {
        var messages = new ResourceManager(typeof(WebhooksResources));
        var english = messages.GetString(key, CultureInfo.GetCultureInfo("en"));
        var arabic = messages.GetString(key, CultureInfo.GetCultureInfo("ar-OM"));
        Assert.False(string.IsNullOrWhiteSpace(english));
        Assert.False(string.IsNullOrWhiteSpace(arabic));
        Assert.NotEqual(english, arabic);
        Assert.Equal(english, messages.GetString(key, CultureInfo.InvariantCulture));
        Assert.Equal(english, messages.GetString(key, CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void StorageMappingRetainsTenantIsolationAndExistingIndexes()
    {
        var model = new ModelBuilder();
        var subscriptions = model.Entity<WebhookSubscription>();
        new WebhookSubscriptionConfiguration().Configure(subscriptions);
        var deliveries = model.Entity<WebhookDelivery>();
        new WebhookDeliveryConfiguration().Configure(deliveries);

        Assert.True(subscriptions.Metadata.IsMultiTenant());
        Assert.True(deliveries.Metadata.IsMultiTenant());
        Assert.Equal("webhooks", subscriptions.Metadata.GetSchema());
        Assert.Equal("webhooks", deliveries.Metadata.GetSchema());
        Assert.Equal("Subscriptions", subscriptions.Metadata.GetTableName());
        Assert.Equal("Deliveries", deliveries.Metadata.GetTableName());
        Assert.Equal("Id", Assert.Single(subscriptions.Metadata.FindPrimaryKey()!.Properties).Name);
        Assert.Equal("Id", Assert.Single(deliveries.Metadata.FindPrimaryKey()!.Properties).Name);
        Assert.Null(subscriptions.Metadata.FindProperty("DomainEvents"));
        Assert.Equal(2048, subscriptions.Metadata.FindProperty("Url")!.GetMaxLength());
        Assert.Equal(4096, subscriptions.Metadata.FindProperty("EventsCsv")!.GetMaxLength());
        Assert.Equal(512, subscriptions.Metadata.FindProperty("ProtectedSecret")!.GetMaxLength());
        Assert.Equal(256, deliveries.Metadata.FindProperty("EventType")!.GetMaxLength());
        Assert.Equal(4096, deliveries.Metadata.FindProperty("ErrorMessage")!.GetMaxLength());
        Assert.False(deliveries.Metadata.FindProperty("PayloadJson")!.IsNullable);
        Assert.Equal("IsActive", Assert.Single(Assert.Single(subscriptions.Metadata.GetIndexes()).Properties).Name);
        Assert.Equal(["AttemptedAtUtc", "SubscriptionId"], deliveries.Metadata.GetIndexes()
            .Select(index => Assert.Single(index.Properties).Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task StoredJobKeepsArgumentOrderAndUsesServerCancellation()
    {
        var jobs = new JobRecorder();
        var dispatcher = new WebhookDispatcher(jobs);
        var subscription = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        await dispatcher.EnqueueAsync("north", subscription, "Sample", "{}", cancellation.Token);
        var job = Assert.IsType<Job>(jobs.Submitted);
        Assert.Equal(typeof(WebhookDispatchJob), job.Type);
        Assert.Equal(nameof(WebhookDispatchJob.DispatchAsync), job.Method.Name);
        Assert.Equal(6, job.Args.Count);
        Assert.Equal(subscription, job.Args[0]);
        Assert.Equal("north", job.Args[1]);
        Assert.Equal("Sample", job.Args[2]);
        Assert.Equal("{}", job.Args[3]);
        Assert.Null(job.Args[4]);
        Assert.Equal(CancellationToken.None, job.Args[5]);
        var retry = Assert.IsType<AutomaticRetryAttribute>(job.Method.GetCustomAttribute<AutomaticRetryAttribute>());
        Assert.Equal(4, retry.Attempts);
        Assert.Equal([30, 120, 600, 3600], retry.DelaysInSeconds);
        Assert.Equal(AttemptsExceededAction.Fail, retry.OnAttemptsExceeded);
    }

    [Theory]
    [InlineData(" ", "Sample", "{}")]
    [InlineData("north", "", "{}")]
    [InlineData("north", "Sample", " ")]
    public async Task InvalidJobsNeverEnterTheQueue(string tenant, string eventType, string payload)
    {
        var jobs = new JobRecorder();
        var dispatcher = new WebhookDispatcher(jobs);
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            dispatcher.EnqueueAsync(tenant, Guid.NewGuid(), eventType, payload, TestContext.Current.CancellationToken));
        Assert.Null(jobs.Submitted);
    }

    private sealed class JobRecorder : IBackgroundJobClient
    {
        internal Job? Submitted { get; private set; }

        public string Create(Job job, IState state)
        {
            Submitted = job;
            return "1";
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }
}
