using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Web.Cors;
using GhaylStack.Framework.Web.HttpResilience;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Framework.Tests.Acceptance;

public sealed class BoundPolicyOptionsTests
{
    [Fact]
    public void Mail_binding_keeps_optional_transports_and_their_sender_details_independent()
    {
        using var empty = new ConfigurationManager();
        using var config = new ConfigurationManager
        {
            ["MailOptions:From"] = "default@example.invalid",
            ["MailOptions:DisplayName"] = "Default",
            ["MailOptions:SMTP:Host"] = "smtp.example.invalid",
            ["MailOptions:SendGrid:From"] = "provider@example.invalid"
        };
        var configured = BindMail(config);
        var missing = BindMail(empty);

        Assert.False(configured.UseSendGrid);
        Assert.NotNull(configured.Smtp);
        Assert.Equal("smtp.example.invalid", configured.Smtp.Host);
        Assert.Equal(0, configured.Smtp.Port);
        Assert.Null(configured.Smtp.UserName);
        Assert.Null(configured.Smtp.Password);
        Assert.NotNull(configured.SendGrid);
        Assert.Equal("provider@example.invalid", configured.SendGrid.From);
        Assert.Null(configured.SendGrid.DisplayName);
        Assert.Null(configured.SendGrid.ApiKey);
        Assert.Equal("default@example.invalid", configured.From);
        Assert.Equal("Default", configured.DisplayName);
        Assert.Null(missing.Smtp);
        Assert.Null(missing.SendGrid);
        Assert.Null(missing.From);
        Assert.Null(missing.DisplayName);

        static MailOptions BindMail(IConfiguration configuration)
        {
            using var services = new ServiceCollection().AddSingleton(configuration)
                .AddGhaylMailing().BuildServiceProvider();
            return services.GetRequiredService<IOptions<MailOptions>>().Value;
        }
    }

    [Fact]
    public void Direct_cors_binding_extends_only_the_target_instances_wildcard_lists()
    {
        var altered = new CorsOptions();
        altered.AllowedHeaders[0] = "X-Local";
        Assert.Equal("*", Assert.Single(altered.AllowedMethods));
        altered.AllowedMethods[0] = "PATCH";

        using var config = new ConfigurationManager
        {
            ["CorsOptions:AllowedHeaders:0"] = "X-Trace",
            ["CorsOptions:AllowedMethods:0"] = "GET"
        };
        var bound = new CorsOptions();
        config.GetSection("CorsOptions").Bind(bound);
        Assert.Equal(["*", "X-Trace"], bound.AllowedHeaders);
        Assert.Equal(["*", "GET"], bound.AllowedMethods);
        Assert.Equal("X-Local", Assert.Single(altered.AllowedHeaders));
        Assert.Equal("PATCH", Assert.Single(altered.AllowedMethods));
    }

    [Fact]
    public void Partial_resilience_binding_changes_the_breaker_without_replacing_retry_and_timeout_defaults()
    {
        var options = new HttpResilienceOptions();
        Assert.Equal(TimeSpan.FromSeconds(5), options.CircuitBreakerBreakDuration);
        Assert.Equal(0.5, options.CircuitBreakerFailureRatio);
        Assert.Equal(10, options.CircuitBreakerMinimumThroughput);
        using var config = new ConfigurationManager
        {
            ["HttpResilienceOptions:CircuitBreakerBreakDuration"] = "00:00:07.250",
            ["HttpResilienceOptions:CircuitBreakerFailureRatio"] = "0.125",
            ["HttpResilienceOptions:CircuitBreakerMinimumThroughput"] = "42"
        };
        config.GetSection("HttpResilienceOptions").Bind(options);

        Assert.Equal(TimeSpan.FromMilliseconds(7250), options.CircuitBreakerBreakDuration);
        Assert.Equal(0.125, options.CircuitBreakerFailureRatio);
        Assert.Equal(42, options.CircuitBreakerMinimumThroughput);
        Assert.True(options.Enabled);
        Assert.Equal(3, options.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromSeconds(1), options.MedianFirstRetryDelay);
        Assert.Equal(TimeSpan.FromSeconds(30), options.TotalTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), options.AttemptTimeout);
    }

    [Fact]
    public async Task Reservation_can_use_the_entire_configured_replay_lifetime()
    {
        using var config = new ConfigurationManager
        {
            ["IdempotencyOptions:DefaultTtl"] = "00:00:02.500",
            ["IdempotencyOptions:ReservationTtl"] = "00:00:02.500"
        };
        using var root = new ServiceCollection().AddGhaylIdempotency(config).BuildServiceProvider();
        await root.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);
        var settings = root.GetRequiredService<IOptions<IdempotencyOptions>>().Value;
        Assert.Equal(TimeSpan.FromMilliseconds(2500), settings.DefaultTtl);
        Assert.Equal(settings.DefaultTtl, settings.ReservationTtl);
    }

    [Fact]
    public async Task Bound_header_policy_extends_path_exclusions_and_keeps_source_lists_separate()
    {
        using var config = new ConfigurationManager
        {
            ["SecurityHeadersOptions:ExcludedPaths:0"] = "/manual",
            ["SecurityHeadersOptions:AllowInlineStyles"] = "false",
            ["SecurityHeadersOptions:ScriptSources:0"] = "https://first.example",
            ["SecurityHeadersOptions:ScriptSources:1"] = "https://second.example",
            ["SecurityHeadersOptions:StyleSources:0"] = "https://style.example"
        };
        using var root = new ServiceCollection()
            .Configure<SecurityHeadersOptions>(config.GetSection("SecurityHeadersOptions"))
            .BuildServiceProvider();
        var app = new ApplicationBuilder(root);
        app.UseGhaylSecurityHeaders().Run(static _ => Task.CompletedTask);
        var pipeline = app.Build();

        foreach (var path in new[] { "/scalar", "/openapi/spec", "/manual/guide" })
        {
            Assert.Empty(await PolicyAsync(path));
        }

        var policy = await PolicyAsync("/manuals");
        Assert.Contains("script-src 'self' https: https://first.example https://second.example;", policy, StringComparison.Ordinal);
        Assert.Contains("style-src 'self' https://style.example;", policy, StringComparison.Ordinal);
        Assert.DoesNotContain("'unsafe-inline'", policy, StringComparison.Ordinal);

        async Task<string> PolicyAsync(string path)
        {
            var context = new DefaultHttpContext { RequestServices = root };
            context.Request.Path = path;
            await pipeline(context);
            return context.Response.Headers["Content-Security-Policy"].ToString();
        }
    }
}
