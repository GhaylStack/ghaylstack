using Finbuckle.MultiTenant.AspNetCore.Extensions;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace GhaylStack.Modules.Multitenancy.Tests.Acceptance;

public sealed class TenantMissingBindingCleanupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_recovered_home_is_cleared_even_when_the_endpoint_cancels(bool cancel)
    {
        await using var request = new TenantBindingRequest();
        // The identifier strategy cannot find "alpha". The durable ID lookup can.
        await request.SeedAsync(TenantBindingRequest.Tenant("alpha", "alpha-alias"),
            TenantBindingRequest.Tenant("beta"));
        var http = request.Http("alpha");
        var app = new ApplicationBuilder(request.Services);
        app.UseMultiTenant();
        app.Use(async (HttpContext context, RequestDelegate next) =>
        {
            Assert.Null(context.GetTenantInfo<AppTenantInfo>());
            Assert.Null(request.Ambient);
            await next(context);
        });
        new MultitenancyModule().ConfigureMiddleware(app);
        var entered = false;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        http.RequestAborted = cancellation.Token;
        app.Run(async context =>
        {
            await Task.Yield();
            Assert.Equal("alpha", context.GetTenantInfo<AppTenantInfo>()?.Id);
            Assert.Equal("alpha", request.Ambient?.Id);
            entered = true;
            if (cancel)
            {
                await cancellation.CancelAsync();
                context.RequestAborted.ThrowIfCancellationRequested();
            }

            context.Response.StatusCode = StatusCodes.Status204NoContent;
        });

        var pipeline = app.Build();
        if (cancel)
        {
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pipeline(http));
            Assert.Equal(cancellation.Token, error.CancellationToken);
        }
        else
        {
            await pipeline(http);
            Assert.Equal(StatusCodes.Status204NoContent, http.Response.StatusCode);
        }

        Assert.True(entered);
        Assert.Null(http.GetTenantInfo<AppTenantInfo>());
        Assert.Null(request.Ambient);
    }
}
