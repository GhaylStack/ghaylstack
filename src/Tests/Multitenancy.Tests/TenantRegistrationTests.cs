using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Multitenancy.Tests;

public sealed class TenantRegistrationTests
{
    [Fact]
    public void A_null_host_fails_before_any_resolution_attempt()
    {
        Assert.Throws<ArgumentNullException>("app",
            () => GhaylStack.Modules.Multitenancy.Extensions.UseGhaylMultiTenantDatabases(app: null!));
    }

    [Fact]
    public async Task Overlapping_requests_keep_their_own_resolved_or_unknown_tenant()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        var transport = Substitute.For<IServer>();
        transport.Features.Returns(new FeatureCollection());
        builder.Services.AddSingleton(transport);
        builder.Services.AddLogging();

        var selections = 0;
        var reached = 0;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellation = TestContext.Current.CancellationToken;
        var limit = TimeSpan.FromSeconds(15);
        // The strategy reads only synthetic request state. No application header is trusted.
        builder.Services.AddMultiTenant<AppTenantInfo>()
            .WithHttpContextStrategy(context =>
            {
                Interlocked.Increment(ref selections);
                return Task.FromResult<string?>(context.TraceIdentifier);
            })
            .WithInMemoryStore();

        await using var app = builder.Build();
        using (var seed = app.Services.CreateScope())
        {
            var store = seed.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            Assert.True(await store.AddAsync(new AppTenantInfo("first-id", "first") { IsActive = true }));
            Assert.True(await store.AddAsync(new AppTenantInfo("second-id", "second") { IsActive = true }));
        }

        var active = app.UseGhaylMultiTenantDatabases();
        Assert.Same(app, active);
        active.Run(async context =>
        {
            Interlocked.Increment(ref reached);
            var expected = context.TraceIdentifier switch
            {
                "first" => "first-id",
                "second" => "second-id",
                _ => null
            };
            CheckSelection(context, expected);
            if (context.TraceIdentifier == "first")
            {
                entered.TrySetResult();
                await resume.Task.WaitAsync(limit, cancellation);
                CheckSelection(context, expected);
            }
            context.Response.StatusCode = StatusCodes.Status202Accepted;
        });
        var pipeline = ((IApplicationBuilder)app).Build();
        Assert.Equal(0, selections);
        var suspended = SendAsync("first");
        await Task.WhenAll(suspended, WhilePendingAsync(suspended));
        Assert.Equal(3, reached);
        Assert.Equal(3, selections);

        async Task WhilePendingAsync(Task first)
        {
            try
            {
                var observed = await Task.WhenAny(entered.Task, first).WaitAsync(limit, cancellation);
                if (observed == first)
                {
                    await first;
                    Assert.Fail("The first request completed before entering the endpoint.");
                }
                await SendAsync("second");
                await SendAsync("unknown");
            }
            finally
            {
                resume.TrySetResult();
            }
        }

        async Task SendAsync(string identifier)
        {
            using var scope = app.Services.CreateScope();
            var context = new DefaultHttpContext
            {
                RequestServices = scope.ServiceProvider,
                TraceIdentifier = identifier,
                RequestAborted = cancellation
            };
            await pipeline(context);
            Assert.Equal(StatusCodes.Status202Accepted, context.Response.StatusCode);
        }

        static void CheckSelection(HttpContext request, string? expected)
        {
            var accessor = request.RequestServices.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
            Assert.Equal(expected, request.GetTenantInfo<AppTenantInfo>()?.Id);
            Assert.Equal(expected, accessor.MultiTenantContext.TenantInfo?.Id);
        }
    }
}
