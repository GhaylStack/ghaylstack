using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Persistence.Context;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Npgsql;
using Xunit;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class PlatformServicesContractTests
{
    [Fact]
    public void PublicStorageEntrypointsNameTheirMissingArguments()
    {
        using var config = StorageSettings(null, null);
        IServiceCollection absent = null!;
        Assert.Throws<ArgumentNullException>("services", () => absent.AddGhaylLocalFileStorage());
        Assert.Throws<ArgumentNullException>("services", () => absent.AddGhaylStorage(config));
        Assert.Throws<ArgumentNullException>("configuration", () => new ServiceCollection().AddGhaylStorage(null!));
    }

    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("local", "false", false, false)]
    [InlineData("other", "true", false, true)]
    [InlineData("local", "true", false, true)]
    [InlineData("s3", null, true, false)]
    [InlineData("S3", "false", true, false)]
    [InlineData("s3", "true", true, true)]
    public void StorageLifetimesDependOnExplicitMetering(
        string? provider, string? enabled, bool s3, bool metered)
    {
        var services = new ServiceCollection();
        using var settings = StorageSettings(provider, enabled);
        Assert.Same(services, services.AddGhaylStorage(settings));
        var inner = s3 ? typeof(S3StorageService) : typeof(LocalStorageService);
        var lifetime = s3 ? ServiceLifetime.Transient : ServiceLifetime.Scoped;
        Assert.Equal(lifetime, Assert.Single(services, d => d.ServiceType == inner).Lifetime);
        var storage = Assert.Single(services, d => d.ServiceType == typeof(IStorageService));
        Assert.False(storage.IsKeyedService);
        Assert.Equal(metered ? ServiceLifetime.Scoped : lifetime, storage.Lifetime);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(QuotaMeteredStorageService));
        if (metered)
        {
            Assert.NotNull(storage.ImplementationFactory);
        }
    }

    [Theory]
    [InlineData(true, "true")]
    [InlineData(false, null)]
    [InlineData(false, "false")]
    public void UnmeteredLocalStorageResolvesOncePerScopeWithoutAnyQuotaService(bool direct, string? enabled)
    {
        var services = new ServiceCollection();
        using var settings = StorageSettings("local", enabled);
        services.AddSingleton<IConfiguration>(settings);
        services.AddSingleton(Substitute.For<IWebHostEnvironment>());
        var registered = direct ? services.AddGhaylLocalFileStorage() : services.AddGhaylStorage(settings);
        Assert.Same(services, registered);
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        var storage = first.ServiceProvider.GetRequiredService<IStorageService>();
        Assert.IsType<LocalStorageService>(storage);
        Assert.Same(storage, first.ServiceProvider.GetRequiredService<IStorageService>());
        Assert.NotSame(storage, second.ServiceProvider.GetRequiredService<IStorageService>());
    }

    [Fact]
    public void MeteringAppendsFactoriesWithoutReplacingEarlierRegistrations()
    {
        var services = new ServiceCollection();
        var previous = Substitute.For<IStorageService>();
        services.AddSingleton(previous);
        using var settings = StorageSettings("local", "true");
        services.AddGhaylStorage(settings);
        services.AddGhaylStorage(settings);

        Assert.Collection(services.Where(item => item.ServiceType == typeof(IStorageService)),
            item => Assert.Same(previous, item.ImplementationInstance),
            AssertScopedFactory, AssertScopedFactory);

        static void AssertScopedFactory(ServiceDescriptor descriptor)
        {
            Assert.False(descriptor.IsKeyedService);
            Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
            Assert.NotNull(descriptor.ImplementationFactory);
        }
    }

    [Fact]
    public void MeteringResolvesEachOverrideFromTheScopeThatFirstRequestsStorage()
    {
        var services = new ServiceCollection();
        var resolutions = new List<(IServiceProvider Provider, Type Dependency)>();
        services.AddScoped<IStorageService>(_ => throw new InvalidOperationException("unrelated registration"));
        using var settings = StorageSettings("local", "true");
        services.AddGhaylStorage(settings);
        Track(() => new LocalStorageService(Substitute.For<IWebHostEnvironment>()));
        Track(() => Substitute.For<IQuotaService>());
        Track(() => Tenant("fir"));
        Track(() => Substitute.For<ILogger<QuotaMeteredStorageService>>());
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var left = root.CreateScope();
        using var right = root.CreateScope();
        Assert.Empty(resolutions);

        var first = ResolveTwice(left);
        Assert.All(resolutions, entry => Assert.Same(left.ServiceProvider, entry.Provider));
        var second = ResolveTwice(right);
        Assert.NotSame(first, second);

        void Track<T>(Func<T> factory) where T : class
        {
            services.AddScoped(provider =>
            {
                resolutions.Add((provider, typeof(T)));
                return factory();
            });
        }

        IStorageService ResolveTwice(IServiceScope scope)
        {
            var service = scope.ServiceProvider.GetRequiredService<IStorageService>();
            Assert.IsType<QuotaMeteredStorageService>(service);
            Assert.Same(service, scope.ServiceProvider.GetRequiredService<IStorageService>());
            var types = resolutions.Where(r => r.Provider == scope.ServiceProvider).Select(r => r.Dependency);
            Assert.Equivalent(new[] { typeof(LocalStorageService), typeof(IQuotaService),
                typeof(IMultiTenantContextAccessor<AppTenantInfo>), typeof(ILogger<QuotaMeteredStorageService>) },
                types, strict: true);
            return service;
        }
    }

    [Theory]
    [InlineData(typeof(LocalStorageService))]
    [InlineData(typeof(IQuotaService))]
    [InlineData(typeof(IMultiTenantContextAccessor<AppTenantInfo>))]
    [InlineData(typeof(ILogger<QuotaMeteredStorageService>))]
    public void MeteredStorageRequiresEachDependencyAtResolution(Type missing)
    {
        var services = new ServiceCollection();
        using var settings = StorageSettings("local", "true");
        services.AddGhaylStorage(settings);
        services.AddScoped(_ => new LocalStorageService(Substitute.For<IWebHostEnvironment>()));
        services.AddScoped(_ => Substitute.For<IQuotaService>());
        services.AddScoped(_ => Tenant("fir"));
        services.AddScoped(_ => Substitute.For<ILogger<QuotaMeteredStorageService>>());
        services.RemoveAll(missing);
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        var error = Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<IStorageService>());
        Assert.Contains(missing.Name.Split('`')[0], error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("s3")]
    public void ConcreteProviderFailureRemainsDeferredAndUnchanged(string provider)
    {
        var failure = new InvalidOperationException("provider unavailable");
        var services = new ServiceCollection();
        using var settings = StorageSettings(provider, "true");
        services.AddGhaylStorage(settings);
        services.AddScoped(_ => Substitute.For<IQuotaService>());
        services.AddScoped(_ => Tenant("fir"));
        services.AddScoped(_ => Substitute.For<ILogger<QuotaMeteredStorageService>>());
        if (provider == "s3")
        {
            services.AddTransient<S3StorageService>(_ => throw failure);
        }
        else
        {
            services.AddScoped<LocalStorageService>(_ => throw failure);
        }

        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<IStorageService>()));
    }

    private static ConfigurationManager StorageSettings(string? provider, string? enabled)
    {
        var config = new ConfigurationManager();
        if (provider is not null)
        {
            config["Storage:Provider"] = provider;
        }

        if (enabled is not null)
        {
            config["QuotaOptions:Enabled"] = enabled;
        }

        return config;
    }

    private static IMultiTenantContextAccessor<AppTenantInfo> Tenant(string id, string connectionString = "")
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var tenant = new AppTenantInfo(id, id, id) { ConnectionString = connectionString };
        var context = new MultiTenantContext<AppTenantInfo>(tenant);
        accessor.MultiTenantContext.Returns(context);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(context);
        return accessor;
    }

    [Theory]
    [InlineData("quotaService", true, false, false, false, false)]
    [InlineData("tenantAccessor", false, true, false, false, false)]
    [InlineData("options", false, false, true, false, false)]
    [InlineData("logger", false, false, false, true, false)]
    [InlineData("timeProvider", false, false, false, false, true)]
    [InlineData("quotaService", true, true, true, true, true)]
    [InlineData("tenantAccessor", false, true, true, true, true)]
    [InlineData("options", false, false, true, true, true)]
    [InlineData("logger", false, false, false, true, true)]
    public void ConstructorIdentifiesTheFirstMissingCollaborator(
        string expected, bool omitQuota, bool omitAccessor, bool omitOptions, bool omitLogger, bool omitClock)
    {
        Assert.Throws<ArgumentNullException>(expected, () => new QuotaEnforcementMiddleware(
            omitQuota ? null! : Substitute.For<IQuotaService>(),
            omitAccessor ? null! : Tenant("oak"),
            omitOptions ? null! : new QuotaOptions(),
            omitLogger ? null! : Substitute.For<ILogger<QuotaEnforcementMiddleware>>(),
            omitClock ? null! : TimeProvider.System));
    }

    [Fact]
    public async Task ConstructionIsSilentAndChangesToOptionsAndTenantApplyToTheNextCall()
    {
        var quota = new Admission();
        var accessor = Tenant("oak");
        var settings = new QuotaOptions();
        var log = Substitute.For<ILogger<QuotaEnforcementMiddleware>>();
        var clock = Substitute.For<TimeProvider>();
        accessor.ClearReceivedCalls();
        var middleware = new QuotaEnforcementMiddleware(quota, accessor, settings, log, clock);
        Assert.Empty(accessor.ReceivedCalls());
        Assert.Empty(log.ReceivedCalls());
        Assert.Empty(clock.ReceivedCalls());
        Assert.Empty(quota.Charges);

        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var request = new DefaultHttpContext { RequestAborted = source.Token };
        request.Request.Path = "/orders";
        var calls = 0;
        settings.Enabled = false;
        await middleware.InvokeAsync(request, Next);
        Assert.Empty(quota.Charges);
        Assert.Equal(1, calls);

        settings.Enabled = true;
        var replacement = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("root", "root"));
        accessor.MultiTenantContext.Returns(replacement);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(replacement);
        await middleware.InvokeAsync(request, Next);
        Assert.Equal(2, calls);
        Assert.Equal(("root", QuotaResource.ApiCalls, 1L, source.Token), Assert.Single(quota.Charges));
        Assert.False(request.Items.ContainsKey(HttpContextItemKeys.QuotaRejected));

        Task Next(HttpContext received)
        {
            Assert.Same(request, received);
            calls++;
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData("/HEALTH", "oak", false)]
    [InlineData("/healthz/status", "oak", false)]
    [InlineData("/ready", "oak", false)]
    [InlineData("/live/sub", "oak", false)]
    [InlineData("/Alive", "oak", false)]
    [InlineData("/mEtRiCs/", "oak", false)]
    [InlineData("/orders", " ", false)]
    [InlineData("/healthy", "oak", true)]
    [InlineData("/other/metrics", "oak", true)]
    [InlineData("/ready1", "oak", true)]
    public async Task RegisteredMiddlewareExemptsOnlyWholeInitialSegmentsOrBlankTenants(
        string path, string tenant, bool charge)
    {
        var services = new ServiceCollection();
        using var settings = StorageSettings(null, "true");
        var quota = new Admission();
        services.AddGhaylQuotas(settings);
        services.AddSingleton(Tenant(tenant));
        services.AddSingleton<IQuotaService>(quota);
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var scope = root.CreateScope();
        var middleware = scope.ServiceProvider.GetRequiredService<QuotaEnforcementMiddleware>();
        Assert.NotSame(middleware, scope.ServiceProvider.GetRequiredService<QuotaEnforcementMiddleware>());
        var context = new DefaultHttpContext { RequestAborted = TestContext.Current.CancellationToken };
        context.Request.Path = path;
        var calls = 0;
        await middleware.InvokeAsync(context, _ =>
        {
            calls++;
            return Task.CompletedTask;
        });
        Assert.Equal(1, calls);
        if (charge)
        {
            Assert.Equal((tenant, QuotaResource.ApiCalls, 1L, context.RequestAborted), Assert.Single(quota.Charges));
        }
        else
        {
            Assert.Empty(quota.Charges);
        }
    }

    [Fact]
    public async Task MissingInvocationArgumentsAreRejectedBeforeCharging()
    {
        var quota = new Admission();
        var middleware = new QuotaEnforcementMiddleware(quota, Tenant("oak"), new QuotaOptions(),
            new RejectionLog(), TimeProvider.System);
        await Assert.ThrowsAsync<ArgumentNullException>("context", () => middleware.InvokeAsync(null!, Next));
        await Assert.ThrowsAsync<ArgumentNullException>("next",
            () => middleware.InvokeAsync(new DefaultHttpContext(), null!));
        Assert.Empty(quota.Charges);
        static Task Next(HttpContext _) => throw new InvalidOperationException("Unexpected downstream call.");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task ServiceAndDownstreamErrorsPropagateWithoutRetries(bool failInQuota, bool cancel)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        if (cancel)
        {
            await source.CancelAsync();
        }

        Exception failure = cancel ? new OperationCanceledException(source.Token) : new InvalidOperationException();
        var quota = new Admission { Failure = failInQuota ? failure : null };
        var middleware = new QuotaEnforcementMiddleware(quota, Tenant("fir"), new QuotaOptions(),
            new RejectionLog(), TimeProvider.System);
        var request = new DefaultHttpContext { RequestAborted = source.Token };
        var calls = 0;
        var propagated = await Record.ExceptionAsync(() => middleware.InvokeAsync(request, _ =>
        {
            calls++;
            return Task.FromException(failure);
        }));
        Assert.Same(failure, propagated);
        Assert.Equal(failInQuota ? 0 : 1, calls);
        Assert.Equal(("fir", QuotaResource.ApiCalls, 1L, source.Token), Assert.Single(quota.Charges));
        Assert.False(request.Items.ContainsKey(HttpContextItemKeys.QuotaRejected));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(-500, null, false)]
    [InlineData(0, null, false)]
    [InlineData(1, "1", true)]
    [InlineData(1000, "1", true)]
    [InlineData(1001, "2", true)]
    public async Task RefusalUsesTheSuppliedClockAndWritesOneAuditableProblem(
        int? resetMilliseconds, string? retryAfter, bool includeIdentifiers)
    {
        var now = new DateTimeOffset(2032, 4, 1, 14, 31, 13, TimeSpan.Zero);
        var reset = now.AddMilliseconds(resetMilliseconds.GetValueOrDefault());
        var quota = new Admission
        {
            Result = new(false, QuotaResource.ApiCalls, 1025, 1024, resetMilliseconds.HasValue ? reset : null)
        };
        var log = new RejectionLog();
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(now);
        var middleware = new QuotaEnforcementMiddleware(quota, Tenant("fir"), new QuotaOptions(), log, clock);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var payload = new MemoryStream();
        var context = new DefaultHttpContext { RequestAborted = source.Token, TraceIdentifier = "request-87" };
        context.Response.Body = payload;
        context.Response.Headers.RetryAfter = "9999";
        context.Request.Path = "/catalog/53";
        using var activity = new Activity("request");
        if (includeIdentifiers)
        {
            activity.SetIdFormat(ActivityIdFormat.W3C).Start();
            context.Request.Headers["X-Correlation-ID"] = new[] { "first", "second" };
        }

        await middleware.InvokeAsync(context, _ => throw new InvalidOperationException("Refusal must stop here."));
        Assert.Equal(("fir", QuotaResource.ApiCalls, 1L, source.Token), Assert.Single(quota.Charges));
        Assert.True(Assert.IsType<bool>(context.Items[HttpContextItemKeys.QuotaRejected]));
        var rejection = Assert.Single(log.Events);
        Assert.Equal(LogLevel.Warning, rejection.Level);
        Assert.Equal(1502, rejection.Event.Id);
        Assert.Equal("Rejected", rejection.Event.Name);
        Assert.Equal(QuotaResource.ApiCalls, rejection.Fields["Resource"]);
        Assert.Equal(1025L, rejection.Fields["CurrentUsage"]);
        Assert.Equal(1024L, rejection.Fields["Limit"]);

        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);
        Assert.Equal(retryAfter is not null, context.Response.Headers.ContainsKey("Retry-After"));
        Assert.Equal(retryAfter, context.Response.Headers.RetryAfter.SingleOrDefault());
        using var json = JsonDocument.Parse(payload.ToArray());
        var problem = json.RootElement;
        Assert.Equal("Quota Exceeded", problem.GetProperty("title").GetString());
        Assert.Equal(429, problem.GetProperty("status").GetInt32());
        Assert.Equal("/catalog/53", problem.GetProperty("instance").GetString());
        Assert.Equal("https://datatracker.ietf.org/doc/html/rfc6585#section-4", problem.GetProperty("type").GetString());
        Assert.Equal("Monthly quota for ApiCalls exceeded (1025/1024).", problem.GetProperty("detail").GetString());
        Assert.Equal(Activity.Current?.TraceId.ToString() ?? "request-87", problem.GetProperty("traceId").GetString());
        Assert.Equal(includeIdentifiers ? "first" : "request-87", problem.GetProperty("correlationId").GetString());
        Assert.Equal("ApiCalls", problem.GetProperty("resource").GetString());
        Assert.Equal(1025L, problem.GetProperty("currentUsage").GetInt64());
        Assert.Equal(1024L, problem.GetProperty("limit").GetInt64());
        Assert.Equal(resetMilliseconds.HasValue, problem.TryGetProperty("resetAtUtc", out var actualReset));
        if (resetMilliseconds.HasValue)
        {
            Assert.Equal(reset.ToString("O", CultureInfo.InvariantCulture), actualReset.GetString());
        }
    }

    private sealed class RejectionLog : ILogger<QuotaEnforcementMiddleware>
    {
        public List<(LogLevel Level, EventId Event, Dictionary<string, object?> Fields)> Events { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var pairs = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state);
            Events.Add((logLevel, eventId, new Dictionary<string, object?>(pairs, StringComparer.Ordinal)));
        }
    }

    private sealed class Admission : IQuotaService
    {
        public List<(string Tenant, QuotaResource Resource, long Amount, CancellationToken Token)> Charges { get; } = [];
        public QuotaCheckResult Result { get; init; } = new(true, QuotaResource.ApiCalls, 1, 3, null);
        public Exception? Failure { get; init; }

        public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        {
            Charges.Add((tenantId, resource, amount, ct));
            return Failure is null ? ValueTask.FromResult(Result) : ValueTask.FromException<QuotaCheckResult>(Failure);
        }

        public ValueTask<QuotaCheckResult> CheckAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
            => throw new InvalidOperationException("Checking and recording must be atomic.");

        public ValueTask<long> RecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
            => throw new InvalidOperationException("Separate record operation.");

        public ValueTask<long> GetCurrentAsync(string tenantId, QuotaResource resource, CancellationToken ct = default)
            => throw new InvalidOperationException("Unexpected usage query.");

        public ValueTask<long> GetForPeriodAsync(
            string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default)
            => throw new InvalidOperationException("Unexpected period query.");
    }

    [Fact]
    public void ContextValidatesTheModelBuilderBeforeConfiguringEntities()
    {
        var options = new DbContextOptionsBuilder<SampleContext>().UseSqlite("Data Source=:memory:").Options;
        using var context = new SampleContext(Tenant("oak"), options);
        Assert.Throws<ArgumentNullException>("modelBuilder", context.ApplyToNull);
    }

    [Fact]
    public void IsolationAppliesOnlyToEligibleEntitiesAndUniqueIndexes()
    {
        var options = new DbContextOptionsBuilder<SampleContext>().UseSqlite("Data Source=:memory:").Options;
        using var context = new SampleContext(Tenant("oak"), options);
        var model = context.Model;
        var row = model.FindEntityType(typeof(Entry))!;
        var unique = Assert.Single(row.GetIndexes(), i => i.IsUnique);
        Assert.Equal(["Code", "TenantId"], unique.Properties.Select(p => p.Name).Order(StringComparer.Ordinal));
        var ordinary = Assert.Single(row.GetIndexes(), i => !i.IsUnique && i.Properties[0].Name == "Visible");
        Assert.Equal("Visible", Assert.Single(ordinary.Properties).Name);
        Assert.Single(row.GetDeclaredQueryFilters(), f => f.Key == "SoftDelete");
        Assert.Empty(model.FindEntityType(typeof(SpecialEntry))!.GetDeclaredQueryFilters());
        Assert.NotNull(model.FindEntityType("Pins")!.FindProperty("TenantId"));
        Assert.Single(model.FindEntityType(typeof(AlreadyScoped))!.GetProperties(),
            p => p.Name.StartsWith("TenantId", StringComparison.Ordinal));
        foreach (var type in new[] { typeof(GlobalRow), typeof(Details), typeof(Report) })
        {
            Assert.Null(model.FindEntityType(type)!.FindProperty("TenantId"));
        }

        Assert.Empty(model.FindEntityType(typeof(Details))!.GetDeclaredQueryFilters());
        foreach (var name in new[] { "PinnedNotes", "RecentNotes" })
        {
            var shared = model.FindEntityType(name)!;
            Assert.NotNull(shared.FindProperty("TenantId"));
            Assert.Single(shared.GetDeclaredQueryFilters(), filter => filter.Key == "SoftDelete");
            var sql = context.Set<Note>(name).Select(note => note.Id).ToQueryString();
            Assert.Contains(name, sql, StringComparison.Ordinal);
            Assert.Contains("TenantId", sql, StringComparison.Ordinal);
            Assert.Contains("IsDeleted", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SuppressingSoftDeleteKeepsThePublicationAndTenantFiltersInSql()
    {
        var token = TestContext.Current.CancellationToken;
        await using var memory = new SqliteConnection("Data Source=:memory:");
        await memory.OpenAsync(token);
        var options = new DbContextOptionsBuilder<SampleContext>().UseSqlite(memory).Options;
        await using var oak = new SampleContext(Tenant("oak"), options);
        await using var fir = new SampleContext(Tenant("fir"), options);
        await oak.Database.EnsureCreatedAsync(token);
        oak.AddRange(new Entry { Code = "active", Visible = true },
            new SpecialEntry { Code = "archived", Visible = true, IsDeleted = true },
            new Entry { Code = "draft" }, new Entry { Code = "hidden", IsDeleted = true });
        oak.Set<Dictionary<string, object>>("Pins").Add(new() { ["Id"] = 11 });
        await oak.SaveChangesAsync(token);
        fir.AddRange(new Entry { Code = "active", Visible = true },
            new Entry { Code = "private", Visible = true, IsDeleted = true });
        fir.Set<Dictionary<string, object>>("Pins").Add(new() { ["Id"] = 22 });
        await fir.SaveChangesAsync(token);
        oak.ChangeTracker.Clear();
        fir.ChangeTracker.Clear();

        var rows = oak.Set<Entry>();
        var withDeleted = rows.IgnoreQueryFilters(["SoftDelete"]);
        Assert.Equal(["active"], await rows.Select(e => e.Code).ToListAsync(token));
        Assert.Equal(["active", "archived"],
            await withDeleted.OrderBy(e => e.Code).Select(e => e.Code).ToListAsync(token));
        Assert.Equal(["archived"], await withDeleted.OfType<SpecialEntry>().Select(e => e.Code).ToListAsync(token));
        Assert.Equal(["active", "draft"], await rows.IgnoreQueryFilters(["Published"])
            .OrderBy(e => e.Code).Select(e => e.Code).ToListAsync(token));
        Assert.Equal(["active", "archived", "draft", "hidden"], await rows.IgnoreQueryFilters(["Published", "SoftDelete"])
            .OrderBy(e => e.Code).Select(e => e.Code).ToListAsync(token));
        Assert.Equal(["active", "private"], await fir.Set<Entry>().IgnoreQueryFilters(["SoftDelete"])
            .OrderBy(e => e.Code).Select(e => e.Code).ToListAsync(token));
        var pin = await fir.Set<Dictionary<string, object>>("Pins").SingleAsync(token);
        Assert.Equal(22, pin["Id"]);
        Assert.Contains("IsDeleted", rows.Select(e => e.Id).ToQueryString(), StringComparison.Ordinal);
        var sql = withDeleted.Select(e => e.Id).ToQueryString();
        Assert.DoesNotContain("IsDeleted", sql, StringComparison.Ordinal);
        Assert.Contains("TenantId", sql, StringComparison.Ordinal);
        Assert.Contains("Visible", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancellationPrecedesMismatchValidationAndNeitherCaseWritesARow()
    {
        var token = TestContext.Current.CancellationToken;
        await using var memory = new SqliteConnection("Data Source=:memory:");
        await memory.OpenAsync(token);
        var options = new DbContextOptionsBuilder<SampleContext>().UseSqlite(memory).Options;
        await using var context = new SampleContext(Tenant("oak"), options);
        await context.Database.EnsureCreatedAsync(token);
        var entity = context.Add(new Entry { Code = "foreign", Visible = true });
        entity.Property("TenantId").CurrentValue = "fir";
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        await source.CancelAsync();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => context.SaveChangesAsync(source.Token));
        Assert.Equal(source.Token, cancellation.CancellationToken);
        await Assert.ThrowsAsync<MultiTenantException>(() => context.SaveChangesAsync(token));
        context.ChangeTracker.Clear();
        Assert.Empty(await context.Set<Entry>().IgnoreQueryFilters().ToListAsync(token));
    }

    [Fact]
    public void DedicatedAndSharedDesignTimeConnectionsRemainDistinctWithoutOpeningPostgres()
    {
        const string shared = "Host=shared.invalid;Database=all";
        const string dedicated = "Host=dedicated.invalid;Database=oak";
        var options = new DbContextOptionsBuilder<SampleContext>().UseNpgsql(shared).Options;
        using var fir = new SampleContext(Tenant("fir", " "), options);
        using var oak = new SampleContext(Tenant("oak", dedicated), options);
        Assert.Equal(shared, fir.Database.GetConnectionString());
        Assert.Equal(dedicated, oak.Database.GetConnectionString());
        var sql = oak.Set<Entry>().Select(e => e.Code).ToQueryString();
        Assert.Contains("TenantId", sql, StringComparison.Ordinal);
        Assert.Contains("IsDeleted", sql, StringComparison.Ordinal);
        Assert.Contains("Visible", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void DedicatedRuntimeConnectionIsObtainedFromItsRequestScope()
    {
        const string dedicated = "Host=dedicated.invalid;Database=oak";
        using var connection = new NpgsqlConnection(dedicated);
        var scoped = Substitute.For<IScopedDbConnectionProvider>();
        scoped.GetConnection(DbProviders.PostgreSQL, dedicated).Returns(connection);
        var services = new ServiceCollection();
        services.AddScoped(_ => scoped);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var options = new DbContextOptionsBuilder<SampleContext>()
            .UseNpgsql("Host=shared.invalid;Database=all")
            .UseApplicationServiceProvider(scope.ServiceProvider).Options;
        using var context = new SampleContext(Tenant("oak", dedicated), options);
        Assert.Same(connection, context.Database.GetDbConnection());
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        scoped.Received(1).GetConnection(DbProviders.PostgreSQL, dedicated);
    }

    private sealed class SampleContext(
        IMultiTenantContextAccessor<AppTenantInfo> accessor,
        DbContextOptions<SampleContext> options)
        : BaseDbContext(accessor, options, Options.Create(new DatabaseOptions
        {
            Provider = DbProviders.PostgreSQL,
            MigrationsAssembly = "Framework.Tests"
        }), Substitute.For<IHostEnvironment>())
    {
        public void ApplyToNull() => base.OnModelCreating(null!);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var entries = modelBuilder.Entity<Entry>();
            entries.HasIndex(e => e.Code).IsUnique();
            entries.HasIndex(e => e.Visible);
            entries.HasQueryFilter("Published", e => e.Visible);
            modelBuilder.Entity<SpecialEntry>().HasBaseType<Entry>();
            modelBuilder.Entity<GlobalRow>().OwnsOne(x => x.Details);
            modelBuilder.Entity<Report>().HasNoKey();
            modelBuilder.Entity<AlreadyScoped>().IsMultiTenant();
            modelBuilder.SharedTypeEntity<Note>("PinnedNotes");
            modelBuilder.SharedTypeEntity<Note>("RecentNotes");
            modelBuilder.SharedTypeEntity<Dictionary<string, object>>("Pins", pins =>
            {
                pins.IndexerProperty<int>("Id");
                pins.HasKey("Id");
            });
            base.OnModelCreating(modelBuilder);
        }
    }

    private class Entry : Removable
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public bool Visible { get; set; }
    }

    private sealed class SpecialEntry : Entry;
    private sealed class GlobalRow : IGlobalEntity
    {
        public int Id { get; set; }
        public Details Details { get; set; } = new();
    }

    private sealed class Note : Removable { public int Id { get; set; } }
    private sealed class Details : Removable;

    private abstract class Removable : ISoftDeletable
    {
        public bool IsDeleted { get; set; }
        public string? DeletedBy { get; set; }
        public DateTimeOffset? DeletedOnUtc { get; set; }
    }

    private sealed class AlreadyScoped { public int Id { get; set; } }
    private sealed class Report { public int Count { get; set; } }
}
