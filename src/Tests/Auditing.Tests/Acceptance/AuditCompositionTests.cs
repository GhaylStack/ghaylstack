using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

public sealed class AuditCompositionTests
{
    [Fact]
    public void Partial_retention_settings_preserve_opt_in_and_the_UTC_schedule()
    {
        using var settings = new ConfigurationManager
        {
            ["Auditing:Retention:SecurityRetentionDays"] = "-1",
            ["Auditing:Retention:DeleteBatchSize"] = "0"
        };
        var policy = Assert.IsType<AuditRetentionOptions>(
            settings.GetSection("Auditing:Retention").Get<AuditRetentionOptions>());
        Assert.False(policy.Enabled);
        Assert.Equal("30 3 * * *", policy.Cron);
        Assert.Equal(-1, policy.SecurityRetentionDays);
        Assert.Equal(0, policy.DeleteBatchSize);
    }

    [Fact]
    public void Invalid_registration_leaves_the_container_untouched()
    {
        using var settings = new ConfigurationManager();
        var problem = new InvalidOperationException();
        IServiceCollection missing = null!;
        Assert.Throws<ArgumentNullException>("services", () =>
            missing.AddAuditingCore(settings, _ => throw problem));

        var services = new ServiceCollection();
        Assert.Same(problem, Assert.Throws<InvalidOperationException>(() =>
            services.AddAuditingCore(settings, _ => throw problem)));
        Assert.Empty(services);
    }

    [Fact]
    public void Each_request_owns_its_facades_and_shares_the_host_delivery_pipeline()
    {
        var builder = Host.CreateEmptyApplicationBuilder(null);
        var services = builder.Services;
        var requests = new Requests();
        var clock = new Clock();
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IHttpContextAccessor>(requests);
        services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(
            new StaticMultiTenantContextAccessor<AppTenantInfo>(new("north", "north")));
        builder.Configuration["Auditing:MaxRequestBytes"] = "88";
        var configured = new List<AuditHttpOptions>();
        Assert.Same(services, services.AddAuditingCore(builder.Configuration, options =>
        {
            configured.Add(options);
            options.MaxResponseBytes = 123;
        }));
        var options = Assert.Single(configured);
        Assert.Equal(8192, options.MaxRequestBytes);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, d => d.ServiceType == typeof(AuditDbContext)).Lifetime);

        using var host = builder.Build();
        using var first = host.Services.CreateScope();
        using var second = host.Services.CreateScope();
        var left = first.ServiceProvider;
        var right = second.ServiceProvider;
        Assert.Same(clock, left.GetRequiredService<TimeProvider>());
        Assert.Same(requests, right.GetRequiredService<IHttpContextAccessor>());
        Assert.Same(options, left.GetRequiredService<AuditHttpOptions>());
        Assert.Same(options, right.GetRequiredService<AuditHttpOptions>());
        Assert.Equal(123, options.MaxResponseBytes);
        VerifyScope<IAuditClient, DefaultAuditClient>(left, right);
        VerifyScope<ISecurityAudit, SecurityAudit>(left, right);
        VerifyScope<IAuditScope, HttpAuditScope>(left, right);
        VerifySingleton<IAuditSerializer, SystemTextJsonAuditSerializer>(left, right);
        VerifySingleton<IAuditSink, SqlAuditSink>(left, right);
        VerifySingleton<IAuditDlqSink, FileAuditDlqSink>(left, right);
        VerifySingleton<IHostedService, AuditBackgroundWorker>(left, right);

        var queue = host.Services.GetRequiredService<ChannelAuditPublisher>();
        Assert.Same(queue, left.GetRequiredService<IAuditPublisher>());
        Assert.Same(queue, right.GetRequiredService<IAuditPublisher>());
        requests.HttpContext = new DefaultHttpContext { RequestServices = left };
        Assert.Same(left.GetRequiredService<IAuditScope>(), queue.CurrentScope);
        requests.HttpContext = new DefaultHttpContext { RequestServices = right };
        Assert.Same(right.GetRequiredService<IAuditScope>(), queue.CurrentScope);
    }

    private static void VerifyScope<TService, TImplementation>(IServiceProvider left, IServiceProvider right)
        where TService : class
        where TImplementation : class, TService
    {
        var instance = Assert.IsType<TImplementation>(left.GetRequiredService<TService>());
        Assert.Same(instance, left.GetRequiredService<TService>());
        Assert.NotSame(instance, right.GetRequiredService<TService>());
    }

    private static void VerifySingleton<TService, TImplementation>(IServiceProvider left, IServiceProvider right)
        where TService : class
        where TImplementation : class, TService
    {
        var instance = Assert.Single(left.GetServices<TService>(), item => item is TImplementation);
        Assert.Same(instance, Assert.Single(right.GetServices<TService>(), item => item is TImplementation));
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch;
    }

    private sealed class Requests : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }
}
