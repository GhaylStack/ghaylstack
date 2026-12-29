using GhaylStack.Framework.Web.HttpResilience;
using GhaylStack.Framework.Web.Idempotency;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace GhaylStack.Framework.Tests.Web;

public sealed class IndependentIntegrationOptionsTests
{
    [Theory]
    [InlineData("HeaderName", " ")]
    [InlineData("MaxKeyLength", "0")]
    [InlineData("DefaultTtl", "00:00:00")]
    [InlineData("ReservationTtl", "00:00:00")]
    [InlineData("ReservationTtl", "2.00:00:00")]
    public void InvalidReservationSettingsAreRejected(string name, string value)
    {
        using var config = new ConfigurationManager { [$"IdempotencyOptions:{name}"] = value };
        var services = new ServiceCollection();
        Assert.Same(services, services.AddGhaylIdempotency(config));
        using var provider = services.BuildServiceProvider();
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<IdempotencyOptions>>().Value);
    }

    [Fact]
    public void LegacyRegistrationHonorsTheSameConfiguration()
    {
        using var config = new ConfigurationManager
        {
            ["IdempotencyOptions:HeaderName"] = "Sequence",
            ["IdempotencyOptions:MaxKeyLength"] = "37"
        };
        var services = new ServiceCollection();
        Assert.Same(services, services.AddHeroIdempotency(config));
        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<IdempotencyOptions>>().Value;
        Assert.Equal("Sequence", options.HeaderName);
        Assert.Equal(37, options.MaxKeyLength);
        Assert.Equal(TimeSpan.FromDays(1), options.DefaultTtl);
        Assert.Equal(TimeSpan.FromMinutes(1), options.ReservationTtl);
    }

    [Fact]
    public void DisabledResilienceDoesNotRegisterHandlers()
    {
        var services = new ServiceCollection();
        var builder = services.AddHttpClient("disabled");
        using var config = new ConfigurationManager { ["HttpResilienceOptions:Enabled"] = "false" };
        var before = services.ToArray();
        Assert.Same(builder, builder.AddGhaylResilience(config));
        Assert.Same(builder, builder.AddHeroResilience(config));
        Assert.Equal(before, services.ToArray());
    }

    [Fact]
    public async Task EnabledPolicyRetriesTheOriginalPostWithoutChangingItsId()
    {
        using var config = new ConfigurationManager
        {
            ["HttpResilienceOptions:MaxRetryAttempts"] = "1",
            ["HttpResilienceOptions:MedianFirstRetryDelay"] = "00:00:00.005"
        };
        var services = new ServiceCollection();
        using var handler = new ControlledReceiver();
        var builder = services.AddHttpClient("isolated").ConfigurePrimaryHttpMessageHandler(() => handler);
        Assert.Same(builder, builder.AddGhaylResilience(config));
        using var provider = services.BuildServiceProvider();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient("isolated");
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://example.invalid/receiver");
        var id = Guid.NewGuid().ToString("D");
        request.Headers.Add("X-Webhook-Delivery-Id", id);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal([id, id], handler.Ids);
    }

    private sealed class ControlledReceiver : HttpMessageHandler
    {
        public List<string> Ids { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Ids.Add(request.Headers.GetValues("X-Webhook-Delivery-Id").Single());
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
        }
    }
}
