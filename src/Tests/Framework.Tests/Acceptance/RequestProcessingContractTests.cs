using System.Text.Json;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using GhaylStack.Framework.Web.FeatureFlags;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Versioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.FeatureManagement;
using StackExchange.Redis;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class RequestProcessingContractTests
{
    [Fact]
    public async Task MissingArgumentsAreReportedBeforeRegistrationOrRequestProcessing()
    {
        IServiceCollection absent = null!;
        var services = new ServiceCollection();
        using var configuration = new ConfigurationManager();
        Assert.Throws<ArgumentNullException>("services", () => absent.AddGhaylFeatureFlags(configuration));
        Assert.Throws<ArgumentNullException>("configuration", () => services.AddGhaylFeatureFlags(null!));
        Assert.Empty(services);
        Assert.Throws<ArgumentNullException>("services", () => absent.AddGhaylVersioning());

        var filter = new IdempotencyEndpointFilter();
        var invocation = EndpointFilterInvocationContext.Create(new DefaultHttpContext());
        await Assert.ThrowsAsync<ArgumentNullException>("context", async () =>
        {
            await filter.InvokeAsync(null!, _ => ValueTask.FromResult<object?>(null));
        });
        await Assert.ThrowsAsync<ArgumentNullException>("next", async () =>
        {
            await filter.InvokeAsync(invocation, null!);
        });
    }

    [Fact]
    public async Task FeatureRegistrationUsesTheSuppliedSectionAndKeepsTheHostAccessor()
    {
        using var ambient = new ConfigurationManager { ["FeatureManagement:InvoicePreview"] = "false" };
        using var supplied = new ConfigurationManager
        {
            ["FeatureManagement:InvoicePreview"] = "true",
            ["OutsideFeatureManagement"] = "true"
        };
        var accessor = new HttpContextAccessor();
        var services = new ServiceCollection().AddLogging()
            .AddSingleton<IConfiguration>(ambient)
            .AddSingleton<IHttpContextAccessor>(accessor);
        Assert.Same(services, services.AddGhaylFeatureFlags(supplied));
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        Assert.Same(accessor, provider.GetRequiredService<IHttpContextAccessor>());
        var features = provider.GetRequiredService<IFeatureManager>();
        Assert.True(await features.IsEnabledAsync("InvoicePreview"));
        Assert.False(await features.IsEnabledAsync("OutsideFeatureManagement"));
    }

    [Fact]
    public async Task VersioningRegistersOncePerHostAndPreservesLaterHostOverrides()
    {
        var first = WebApplication.CreateSlimBuilder();
        Assert.Same(first.Services, first.Services.AddGhaylVersioning());
        await using var app = first.Build();
        var versions = app.Services.GetRequiredService<IOptions<ApiVersioningOptions>>().Value;
        Assert.IsType<UrlSegmentApiVersionReader>(versions.ApiVersionReader);
        Assert.True(versions.AssumeDefaultVersionWhenUnspecified);
        Assert.Equal(new ApiVersion(1, 0), versions.DefaultApiVersion);
        Assert.True(versions.ReportApiVersions);
        var explorer = app.Services.GetRequiredService<IOptions<ApiExplorerOptions>>().Value;
        Assert.Equal("'v'VVV", explorer.GroupNameFormat);
        Assert.True(explorer.SubstituteApiVersionInUrl);

        var second = WebApplication.CreateSlimBuilder();
        var services = second.Services.AddGhaylVersioning();
        services.Configure<ApiVersioningOptions>(options => options.DefaultApiVersion = new ApiVersion(3, 1));
        var descriptors = services.ToArray();
        Assert.Same(services, services.AddGhaylVersioning());
        Assert.Equal(descriptors, services.ToArray());
        await using var other = second.Build();
        var customized = other.Services.GetRequiredService<IOptions<ApiVersioningOptions>>().Value;
        Assert.Equal(new ApiVersion(3, 1), customized.DefaultApiVersion);
        Assert.True(customized.ReportApiVersions);
    }

    [Fact]
    public async Task OnlyTheConfiguredKeyDetachesRequestTokensAndIndependentTokensStayLive()
    {
        const string header = "X-Operation";
        await using var provider = new ServiceCollection().AddLogging().AddDistributedMemoryCache()
            .Configure<IdempotencyOptions>(options => options.HeaderName = header).BuildServiceProvider();
        using var client = new CancellationTokenSource();
        using var worker = new CancellationTokenSource();
        using var body = new MemoryStream();
        var http = KeyedWrite(provider, body);
        http.RequestAborted = client.Token;
        var invocation = EndpointFilterInvocationContext.Create(http, client.Token, worker.Token, client.Token);
        var filter = new IdempotencyEndpointFilter();
        var unkeyed = await filter.InvokeAsync(invocation, context =>
        {
            Assert.Equal(client.Token, context.HttpContext.RequestAborted);
            Assert.Equal(client.Token, context.GetArgument<CancellationToken>(0));
            return ValueTask.FromResult<object?>("pass through");
        });
        Assert.Equal("pass through", unkeyed);
        Assert.Empty(body.ToArray());

        http.Request.Headers[header] = Guid.NewGuid().ToString("N");
        await filter.InvokeAsync(invocation, context =>
        {
            Assert.False(context.HttpContext.RequestAborted.CanBeCanceled);
            Assert.False(context.GetArgument<CancellationToken>(0).CanBeCanceled);
            Assert.Equal(worker.Token, context.GetArgument<CancellationToken>(1));
            Assert.False(context.GetArgument<CancellationToken>(2).CanBeCanceled);
            return ValueTask.FromResult<object?>("issued");
        });
        Assert.Equal("issued"u8.ToArray(), body.ToArray());
        Assert.Equal(client.Token, http.RequestAborted);
        Assert.Equal(client.Token, invocation.GetArgument<CancellationToken>(0));
        Assert.Equal(worker.Token, invocation.GetArgument<CancellationToken>(1));
        Assert.Equal(client.Token, invocation.GetArgument<CancellationToken>(2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedisCancellationWithoutClientAbortCanOnlyReplayAnAlreadyCompletedWrite(bool settled)
    {
        var database = Substitute.For<IDatabase>();
        database.LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>())
            .Returns(Task.FromException<bool>(new OperationCanceledException("Redis timeout")));
        var cache = Substitute.For<IDistributedCache>();
        var completed = new CachedIdempotentResponse
        {
            StatusCode = StatusCodes.Status201Created,
            Body = "receipt"u8.ToArray(),
            ContentType = "text/plain",
            Headers = new Dictionary<string, string>
            {
                ["location"] = "/receipts/7",
                ["ETag"] = "unsafe\r\nvalue",
                ["Set-Cookie"] = "private"
            }
        };
        var bytes = settled ? JsonSerializer.SerializeToUtf8Bytes(completed, JsonSerializerOptions.Web) : null;
        cache.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<byte[]?>(null), Task.FromResult<byte[]?>(bytes));
        await using var provider = CreateProvider(database, cache);
        using var body = new MemoryStream();
        var http = KeyedWrite(provider, body);
        var invocations = 0;
        var outcome = await new IdempotencyEndpointFilter().InvokeAsync(
            EndpointFilterInvocationContext.Create(http), _ =>
            {
                invocations++;
                return ValueTask.FromResult<object?>("unexpected");
            });
        await Assert.IsAssignableFrom<IResult>(outcome).ExecuteAsync(http);
        Assert.Equal(0, invocations);
        await database.Received(1).LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>());
        await database.DidNotReceive().LockReleaseAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>());
        var response = http.Response;
        if (settled)
        {
            Assert.Equal(StatusCodes.Status201Created, response.StatusCode);
            Assert.Equal(completed.Body, body.ToArray());
            Assert.Equal("/receipts/7", response.Headers.Location.ToString());
            Assert.Equal("true", response.Headers["Idempotency-Replayed"].ToString());
            Assert.False(response.Headers.ContainsKey("ETag"));
            Assert.False(response.Headers.ContainsKey("Set-Cookie"));
            Assert.False(response.Headers.ContainsKey("Retry-After"));
        }
        else
        {
            Assert.Equal(StatusCodes.Status503ServiceUnavailable, response.StatusCode);
            Assert.Equal("1", response.Headers.RetryAfter.ToString());
            Assert.False(response.Headers.ContainsKey("Idempotency-Replayed"));
            using var problem = JsonDocument.Parse(body.ToArray());
            Assert.Equal("/receipts", problem.RootElement.GetProperty("instance").GetString());
        }
    }

    [Fact]
    public async Task FailedSecondReadStopsTheWriteAndReleasesTheAcquiredReservation()
    {
        var database = Substitute.For<IDatabase>();
        database.LockTakeAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan>()).Returns(true);
        var cache = Substitute.For<IDistributedCache>();
        cache.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<byte[]?>(null), Task.FromException<byte[]?>(new IOException("Read unavailable")));
        await using var provider = CreateProvider(database, cache);
        using var body = new MemoryStream();
        var http = KeyedWrite(provider, body);
        var outcome = await new IdempotencyEndpointFilter().InvokeAsync(
            EndpointFilterInvocationContext.Create(http), _ => throw new InvalidOperationException("Unexpected mutation"));
        await Assert.IsAssignableFrom<IResult>(outcome).ExecuteAsync(http);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, http.Response.StatusCode);
        Assert.Equal("1", http.Response.Headers.RetryAfter.ToString());
        await database.Received(1).LockReleaseAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>());
    }

    private static ServiceProvider CreateProvider(IDatabase database, IDistributedCache cache)
    {
        var connection = Substitute.For<IConnectionMultiplexer>();
        connection.GetDatabase().Returns(database);
        return new ServiceCollection().AddLogging().AddSingleton(connection).AddSingleton(cache).BuildServiceProvider();
    }

    private static DefaultHttpContext KeyedWrite(IServiceProvider provider, Stream body)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = provider,
            RequestAborted = TestContext.Current.CancellationToken
        };
        http.Request.Method = HttpMethods.Post;
        http.Request.Path = "/receipts";
        http.Request.Headers["Idempotency-Key"] = Guid.NewGuid().ToString("N");
        http.Response.Body = body;
        return http;
    }
}
