using System.Globalization;
using System.Net;
using GhaylStack.Framework.Web.HttpResilience;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;

namespace Framework.Tests.Acceptance;

public sealed class HttpResilienceContractTests
{
    [Fact]
    public void Registration_rejects_a_missing_builder_before_a_missing_configuration()
    {
        IHttpClientBuilder missing = null!;
        var builder = new ServiceCollection().AddHttpClient("arguments");

        Assert.Throws<ArgumentNullException>("builder", () => missing.AddGhaylResilience(null!));
        Assert.Throws<ArgumentNullException>("configuration", () => builder.AddGhaylResilience(null!));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void Invalid_settings_fail_binding_even_when_the_handler_is_disabled(string enabled)
    {
        using var configuration = new ConfigurationManager
        {
            ["HttpResilienceOptions:Enabled"] = enabled,
            ["HttpResilienceOptions:CircuitBreakerMinimumThroughput"] = "invalid"
        };
        var services = new ServiceCollection();
        var builder = services.AddHttpClient("binding");
        var before = services.ToArray();

        Assert.Throws<InvalidOperationException>(() => builder.AddGhaylResilience(configuration));

        Assert.Equal(before, services.ToArray());
    }

    [Theory]
    [InlineData(31000, 32500)]
    [InlineData(32500, 32500)]
    [InlineData(47000, 47000)]
    public async Task The_registered_handler_maps_each_setting_and_keeps_a_longer_sampling_window(
        int initialMilliseconds, int expectedMilliseconds)
    {
        using var configuration = new ConfigurationManager
        {
            ["HttpResilienceOptions:Enabled"] = "true",
            ["HttpResilienceOptions:MaxRetryAttempts"] = "2",
            ["HttpResilienceOptions:MedianFirstRetryDelay"] = "00:00:00.125",
            ["HttpResilienceOptions:TotalTimeout"] = "00:00:51.500",
            ["HttpResilienceOptions:AttemptTimeout"] = "00:00:16.250",
            ["HttpResilienceOptions:CircuitBreakerBreakDuration"] = "00:00:07.750",
            ["HttpResilienceOptions:CircuitBreakerMinimumThroughput"] = "37",
            ["HttpResilienceOptions:CircuitBreakerFailureRatio"] = "0.375"
        };
        using var receiver = new Receiver();

        var policy = await ExercisePolicyAsync(configuration, receiver, TimeSpan.FromMilliseconds(initialMilliseconds),
            TestContext.Current.CancellationToken);

        Assert.Equal(1, receiver.Attempts);
        Assert.Equal(2, policy.Retry.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromMilliseconds(125), policy.Retry.Delay);
        Assert.Equal(TimeSpan.FromMilliseconds(51500), policy.TotalRequestTimeout.Timeout);
        Assert.Equal(TimeSpan.FromMilliseconds(16250), policy.AttemptTimeout.Timeout);
        Assert.Equal(TimeSpan.FromMilliseconds(7750), policy.CircuitBreaker.BreakDuration);
        Assert.Equal(37, policy.CircuitBreaker.MinimumThroughput);
        Assert.Equal(0.375, policy.CircuitBreaker.FailureRatio);
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), policy.CircuitBreaker.SamplingDuration);
    }

    [Fact]
    public async Task A_request_canceled_by_its_caller_reaches_the_receiver_once()
    {
        using var caller = new CancellationTokenSource();
        using var receiver = new Receiver(caller.Cancel);
        using var configuration = new ConfigurationManager();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ExercisePolicyAsync(configuration, receiver, TimeSpan.FromSeconds(30), caller.Token));

        Assert.True(receiver.ObservedCancellation);
        Assert.Equal(1, receiver.Attempts);
    }

    [Fact]
    public async Task The_standard_handler_rejects_an_attempt_longer_than_the_total_budget()
    {
        using var configuration = new ConfigurationManager
        {
            ["HttpResilienceOptions:TotalTimeout"] = "00:00:04",
            ["HttpResilienceOptions:AttemptTimeout"] = "00:00:05"
        };
        using var receiver = new Receiver();

        await Assert.ThrowsAsync<OptionsValidationException>(() =>
            ExercisePolicyAsync(configuration, receiver, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(0, receiver.Attempts);
    }

    [Fact]
    public async Task Overflow_while_doubling_the_attempt_timeout_is_not_translated()
    {
        using var configuration = new ConfigurationManager
        {
            ["HttpResilienceOptions:AttemptTimeout"] = TimeSpan.MaxValue.ToString("c", CultureInfo.InvariantCulture)
        };
        using var receiver = new Receiver();

        await Assert.ThrowsAsync<OverflowException>(() =>
            ExercisePolicyAsync(configuration, receiver, TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken));

        Assert.Equal(0, receiver.Attempts);
    }

    private static async Task<HttpStandardResilienceOptions> ExercisePolicyAsync(
        IConfiguration configuration, Receiver receiver, TimeSpan samplingDuration, CancellationToken token)
    {
        var services = new ServiceCollection();
        services.ConfigureAll<HttpStandardResilienceOptions>(options =>
            options.CircuitBreaker.SamplingDuration = samplingDuration);
        var builder = services.AddHttpClient("outbound").ConfigurePrimaryHttpMessageHandler(() => receiver);
        Assert.Same(builder, builder.AddGhaylResilience(configuration));

        // Observe the named policy resolved by the real pipeline without depending on its generated name.
        HttpStandardResilienceOptions? registered = null;
        services.PostConfigureAll<HttpStandardResilienceOptions>(options => registered = options);
        using var provider = services.BuildServiceProvider();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(builder.Name);
        using var response = await client.GetAsync(new Uri("https://example.invalid/contract"), token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<HttpStandardResilienceOptions>(registered);
    }

    private sealed class Receiver(Action? cancel = null) : HttpMessageHandler
    {
        public int Attempts { get; private set; }
        public bool ObservedCancellation { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
            cancel?.Invoke();
            ObservedCancellation = cancellationToken.IsCancellationRequested;
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
