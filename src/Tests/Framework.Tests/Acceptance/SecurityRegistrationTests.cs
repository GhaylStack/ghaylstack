using GhaylStack.Framework.Web.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class SecurityRegistrationTests
{
    [Fact]
    public void A_null_application_fails_at_registration()
    {
        Assert.Throws<ArgumentNullException>("app", () => SecurityExtensions.UseGhaylSecurityHeaders(app: null!));
    }

    [Theory]
    [InlineData(true, "/manual-v2", true)]
    [InlineData(true, "/MaNuAl/report", false)]
    [InlineData(false, "/orders", false)]
    public async Task Registered_policy_runs_between_callers_and_preserves_response_ownership(
        bool enabled, string path, bool protectedPath)
    {
        const string frame = "X-Frame-Options";
        const string content = "Content-Security-Policy";
        const string transport = "Strict-Transport-Security";
        const string originalPolicy = "default-src 'none'";
        var activations = 0;
        var services = new ServiceCollection();
        services.AddTransient<IOptions<SecurityHeadersOptions>>(_ =>
        {
            activations++;
            return Options.Create(new SecurityHeadersOptions { Enabled = enabled, ExcludedPaths = ["/manual"] });
        });
        using var root = services.BuildServiceProvider();
        var builder = new ApplicationBuilder(root);
        var visits = new List<string>();
        builder.Use(next => async http =>
        {
            visits.Add("entered");
            Assert.False(http.Response.Headers.ContainsKey(frame));
            http.Response.Headers[content] = originalPolicy;
            await next(http);
            visits.Add("returned");
        });
        var chained = builder.UseGhaylSecurityHeaders();
        Assert.Same(builder, chained);
        Assert.Empty(visits);
        chained.Run(http =>
        {
            visits.Add("endpoint");
            var headers = http.Response.Headers;
            Assert.Equal(originalPolicy, headers[content].ToString());
            Assert.Equal(protectedPath, headers.ContainsKey(transport));
            Assert.Equal(protectedPath ? "DENY" : string.Empty, headers[frame].ToString());
            http.Response.StatusCode = StatusCodes.Status412PreconditionFailed;
            headers[content] = "frame-ancestors 'none'";
            return Task.CompletedTask;
        });

        var pipeline = builder.Build();
        var exchange = new DefaultHttpContext { RequestServices = root };
        exchange.Request.Path = path;
        exchange.Request.Scheme = "https";
        await pipeline(exchange);

        Assert.Equal(["entered", "endpoint", "returned"], visits);
        Assert.Equal(1, activations);
        Assert.Equal(StatusCodes.Status412PreconditionFailed, exchange.Response.StatusCode);
        Assert.Equal("frame-ancestors 'none'", exchange.Response.Headers[content].ToString());
    }

    [Fact]
    public async Task Endpoint_failure_is_observable_to_the_caller_without_a_second_attempt()
    {
        using var root = new ServiceCollection().AddOptions().BuildServiceProvider();
        var app = new ApplicationBuilder(root);
        var failure = new InvalidOperationException("Downstream fault.");
        var visits = 0;
        app.UseGhaylSecurityHeaders().Run(_ =>
        {
            visits++;
            return Task.FromException(failure);
        });
        var pipeline = app.Build();
        var observed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => pipeline(new DefaultHttpContext { RequestServices = root }));
        Assert.Same(failure, observed);
        Assert.Equal(1, visits);
    }
}
