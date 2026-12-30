using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Primitives;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace Identity.Tests.Acceptance;

public sealed class FreshInstallationContractTests
{
    private const string Canonical = "X-Ghayl-App";
    private const string Alternate = "X-Portal-App";
    private const string Marker = "opaque-client-819";
    private const string Override = "Identity:Compatibility:AppHintHeader";
    private const string Allowed = "CorsOptions:AllowedHeaders:";
    private const string Path = "/api/v1/identity/token/issue";
    private const string Payload = """
        {"email":"sample@tenant.invalid","password":"synthetic-input","twoFactorCode":"007054"}
        """;

    private static readonly TokenResponse Reply = new(
        "synthetic-access", "synthetic-refresh",
        new DateTime(2032, 7, 29, 1, 2, 3, DateTimeKind.Utc),
        new DateTime(2032, 7, 22, 4, 5, 6, DateTimeKind.Utc));

    [Fact]
    public void PublicMappingPreservesConstantsAndRejectsNullReceiver()
    {
        const string header = GenerateTokenEndpoint.GhaylAppHeader;
        const string alias = GenerateTokenEndpoint.AppHeader;
        Assert.Equal(Canonical, header);
        Assert.Equal(Canonical, alias);
        Assert.Equal("admin", GenerateTokenEndpoint.AppAdmin);
        Assert.Equal("dashboard", GenerateTokenEndpoint.AppDashboard);
        Assert.Throws<ArgumentNullException>("endpoint", () => GenerateTokenEndpoint.MapGenerateTokenEndpoint(null!));
    }

    [Fact]
    public void PublicRouteInheritsItsGroupAndDescribesRequestAndResponseTypes()
    {
        using var host = new Routes();
        var endpoint = host.Map();
        Assert.Equal(Path, endpoint.RoutePattern.RawText);
        var metadata = endpoint.Metadata;
        Assert.Equal("POST", Assert.Single(metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods));
        Assert.Equal("IssueJwtTokens", metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName);
        Assert.NotNull(metadata.GetMetadata<IAllowAnonymous>());
        Assert.Equal("auth", metadata.GetRequiredMetadata<EnableRateLimitingAttribute>().PolicyName);
        Assert.False(string.IsNullOrWhiteSpace(metadata.GetRequiredMetadata<IEndpointSummaryMetadata>().Summary));
        Assert.False(string.IsNullOrWhiteSpace(metadata.GetRequiredMetadata<IEndpointDescriptionMetadata>().Description));

        var accepts = metadata.GetRequiredMetadata<IAcceptsMetadata>();
        Assert.Equal(typeof(GenerateTokenCommand), accepts.RequestType);
        Assert.False(accepts.IsOptional);
        Assert.Contains("application/json", accepts.ContentTypes);
        var produces = metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>();
        Assert.Contains(produces, p => p.StatusCode == 200 && p.Type == typeof(TokenResponse));
        Assert.Contains(produces, p => p.StatusCode == 401);
        foreach (var code in new[] { 400, 403, 500 })
        {
            Assert.Contains(produces, p => p.StatusCode == code && p.Type == typeof(ProblemDetails));
        }
    }

    [Fact]
    public void ApiDescriptionHasOnlyTheRequiredTenantAndOptionalCanonicalHintHeaders()
    {
        using var host = new Routes();
        host.Map();
        var groups = host.ServiceProvider.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var api = Assert.Single(groups.ApiDescriptionGroups.Items.SelectMany(group => group.Items));
        Assert.Equal("POST", api.HttpMethod);
        Assert.Equal(Path.TrimStart('/'), api.RelativePath);
        var headers = api.ParameterDescriptions.Where(p => p.Source == BindingSource.Header).ToArray();
        var tenant = Assert.Single(headers, p => p.Name == "tenant");
        Assert.True(tenant.IsRequired);
        var descriptor = Assert.IsAssignableFrom<IParameterInfoParameterDescriptor>(tenant.ParameterDescriptor);
        var defaultValue = descriptor.ParameterInfo.GetCustomAttribute<DefaultValueAttribute>()?.Value;
        Assert.Equal("root", defaultValue as string ?? tenant.DefaultValue as string);
        var app = Assert.Single(headers, p => p.Name == Canonical);
        Assert.False(app.IsRequired);
        Assert.All(headers, p => Assert.True(p == app || p == tenant));
        var body = Assert.Single(api.ParameterDescriptions, p => p.Source == BindingSource.Body);
        Assert.True(body.IsRequired);
        Assert.Equal(typeof(GenerateTokenCommand), body.Type);
    }

    [Theory]
    [InlineData(Override, "")]
    [InlineData(Override, "  ")]
    [InlineData(Override, Canonical)]
    [InlineData(Override, Alternate)]
    [InlineData(Override, Marker)]
    [InlineData(Override + ":Name", Marker)]
    [InlineData("CorsOptions:AllowAll", "true")]
    public void ExplicitCompatibilityOptionsAndPermissiveCorsFailAtRegistration(string key, string value)
    {
        AssertRegistrationFailure(Settings((key, value)));
    }

    [Theory]
    [InlineData(Alternate)]
    [InlineData("x-pOrTaL-apP", Canonical)]
    [InlineData(Canonical, Alternate)]
    [InlineData(Canonical, "X--App")]
    [InlineData(Canonical, "X-App")]
    [InlineData(Canonical, "X-a-App")]
    [InlineData(Canonical, "X-a-b-App")]
    [InlineData(Canonical, "X-~._-App")]
    [InlineData(Canonical, "*")]
    [InlineData("*")]
    [InlineData("tenant", "authorization")]
    [InlineData(Canonical, Canonical)]
    [InlineData(Canonical, "x-GHAYL-app")]
    [InlineData(Canonical, "tenant", "TeNaNt")]
    [InlineData(Canonical, "tenant", "tenant")]
    [InlineData(Canonical, "tenant", "tenant ")]
    [InlineData(Canonical, "")]
    [InlineData(Canonical, "  ")]
    [InlineData(" X-Ghayl-App")]
    [InlineData("X-Ghayl-App ")]
    [InlineData(Canonical, " tenant")]
    [InlineData(Canonical, "tenant\t")]
    public void InvalidHeaderListsFailAtRegistration(params string[] headers)
    {
        AssertRegistrationFailure(AllowList(headers));
    }

    [Theory]
    [InlineData("""{"CorsOptions":{"AllowedHeaders":[]}}""")]
    [InlineData("""{"Identity":{"Compatibility":{"AppHintHeader":{}}}}""")]
    public void EmptyJsonCollectionsAreExplicitConfiguration(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        var configuration = new ConfigurationBuilder().AddJsonStream(input).Build();
        AssertRegistrationFailure(configuration);
    }

    [Fact]
    public void StandaloneAndRestrictedBuildersRegisterIndependently()
    {
        using var standalone = new Routes();
        using var empty = new Routes(Settings());
        using var noList = new Routes(Settings(("CorsOptions:AllowAll", "false")));
        using var restricted = new Routes(AllowList("content-type", "authorization", "tenant", "idempotency-key",
            "x-requested-with", "x-signalr-user-agent", "if-match", "x-ghayl-app"));
        Assert.NotNull(standalone.Map().RequestDelegate);
        Assert.NotNull(empty.Map().RequestDelegate);
        Assert.NotNull(noList.Map().RequestDelegate);
        Assert.NotNull(restricted.Map().RequestDelegate);
    }

    [Fact]
    public async Task ChangingOneAllowListAfterMappingCannotActivateAnotherHintOnEitherBuilder()
    {
        var config = AllowList("tenant", "x-GHaYL-APP", "X-Requested-With");
        using var first = new Routes(config);
        using var second = new Routes(AllowList(Canonical));
        var firstEndpoint = first.Map();
        var secondEndpoint = second.Map();
        config[Allowed + "2"] = Alternate;
        await AssertRejected(first, firstEndpoint, Request("root", alternate: Alternate), 400);
        await AssertRejected(second, secondEndpoint, Request("root", alternate: Alternate), 400);
        await AssertAccepted(first, firstEndpoint, Request("root", "admin"));
        await AssertAccepted(second, secondEndpoint, Request("north", "dashboard"));
    }

    [Theory]
    [InlineData(Alternate, Marker, null, "north")]
    [InlineData(Alternate, "", null, "root")]
    [InlineData(Alternate, " ", "admin", "north")]
    [InlineData(Alternate, "dashboard", "dashboard", "root")]
    [InlineData(Alternate, "ADMIN", "admin", "root")]
    [InlineData(Alternate, "dashboard", "admin", "north")]
    [InlineData(Alternate, "admin", "dashboard", "root")]
    [InlineData("x-POrTAl-aPP", "dAsHbOaRd", null, "root")]
    [InlineData("X--App", Marker, null, "north")]
    [InlineData("X-a-App", Marker, null, "north")]
    [InlineData("X-a-b-App", Marker, null, "north")]
    [InlineData("X-~._-App", Marker, null, "north")]
    [InlineData("X---App", Marker, null, "north")]
    [InlineData("X-App", Marker, null, "north")]
    public async Task AlternateHintsRejectEvenWhenEmptyEquivalentOrOtherwiseAllowed(
        string name, string value, string? canonical, string tenant)
    {
        using var host = new Routes();
        var headers = Request(tenant, canonical, name, value);
        await AssertRejected(host, host.Map(), headers, 400);
    }

    [Theory]
    [InlineData("root", "admin", "admin")]
    [InlineData("root", "dashboard", "dashboard")]
    [InlineData("north", "dashboard", "admin")]
    [InlineData("north", "", "")]
    [InlineData("north", "admin", "")]
    [InlineData("root", "dashboard,admin")]
    [InlineData("north", "admin,admin")]
    [InlineData("north", ",")]
    [InlineData("root", ",dashboard")]
    [InlineData("root", "dashboard,")]
    public async Task AmbiguousApplicationValuesRejectBeforeRootDecision(string tenant, params string[] values)
    {
        using var host = new Routes();
        var headers = Request(tenant);
        headers["x-GhAyL-aPp"] = new StringValues(values);
        await AssertRejected(host, host.Map(), headers, 400);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t ")]
    [InlineData(",")]
    [InlineData("root, north")]
    [InlineData("north,")]
    [InlineData("north", "root")]
    [InlineData("root", "root")]
    [InlineData("north", "")]
    public async Task MalformedTenantRejectsBeforeEvaluatingTheApplication(params string[] tenants)
    {
        using var host = new Routes(activeId: "root");
        var headers = Request("north", "dashboard");
        headers["tenant"] = new StringValues(tenants);
        await AssertRejected(host, host.Map(), headers, 400);
    }

    [Theory]
    [InlineData("north", "")]
    [InlineData("", "north")]
    [InlineData("north", "north")]
    [InlineData("north", "south")]
    [InlineData("north", " ", "south")]
    public async Task MultipleTenantValuesCannotDispatchEvenWithoutAnApplicationHint(params string[] values)
    {
        using var host = new Routes();
        var headers = new HeaderDictionary { ["TeNant"] = new StringValues(values) };
        await AssertRejected(host, host.Map(), headers, 400);
    }

    [Fact]
    public async Task MissingTenantDoesNotUseTheDocumentationDefault()
    {
        using var host = new Routes(activeId: "north");
        var response = await host.Invoke(host.Map(), new HeaderDictionary { [Canonical] = "admin" });
        Assert.Empty(host.Mediator.ReceivedCalls());
        Assert.Equal(400, response.Status);
        AssertNoTokens(response.Body);
    }

    [Theory]
    [InlineData("root", null, "dashboard")]
    [InlineData("  RoOT\t", "north", " DaSHboArD ")]
    [InlineData("north", "root", "dashboard")]
    [InlineData("north", " RoOt ", "\tDashboard ")]
    public async Task SubmittedOrActiveRootIdBlocksTheDashboard(string submitted, string? active, string value)
    {
        using var host = new Routes(activeId: active);
        await AssertRejected(host, host.Map(), Request(submitted, value), 403);
    }

    [Theory]
    [InlineData("root", null, null, "north")]
    [InlineData("root", "", "root", "north")]
    [InlineData("root", " \t ", null, "north")]
    [InlineData("root", "admin", "root", "north")]
    [InlineData("north", " ADMIN ", "root", "north")]
    [InlineData("root", "other", null, "north")]
    [InlineData("root", "dashboard-extra", "root", "north")]
    [InlineData("north", "dashboard", null, "north")]
    [InlineData("north", "dashboard", "north", "root")]
    [InlineData("north", " Dashboard ", "south", "root")]
    public async Task AdmissionsUseIdInsteadOfIdentifierAndPreserveJsonAndRequestToken(
        string submitted, string? app, string? active, string identifier)
    {
        using var host = new Routes(activeId: active, identifier: identifier);
        var headers = Request(submitted, app);
        headers["X-Requested-With"] = "XMLHttpRequest";
        headers["X-SignalR-User-Agent"] = Marker;
        headers["X-Portal-Application"] = Marker;
        headers["Y-Portal-App"] = Marker;
        await AssertAccepted(host, host.Map(), headers);
    }

    [Theory]
    [InlineData("", "application/json", 400)]
    [InlineData("{", "application/json", 400)]
    [InlineData("null", "application/json", 400)]
    [InlineData(Payload, "text/plain", 415)]
    public async Task BodyBindingRejectsMissingMalformedOrNonJsonInput(string body, string contentType, int status)
    {
        using var host = new Routes();
        var response = await host.Invoke(host.Map(), Request("north"), body, contentType);
        Assert.Empty(host.Mediator.ReceivedCalls());
        Assert.Equal(status, response.Status);
        AssertNoTokens(response.Body);
    }

    [Fact]
    public async Task OptionalSecondFactorRemainsNullAndANullReplyIsUnauthorized()
    {
        using var host = new Routes();
        host.Result = null;
        var response = await host.Invoke(host.Map(), Request("north"), """
            {"password":"other-synthetic-input","email":"other@tenant.invalid"}
            """);
        host.AssertSent(new GenerateTokenCommand("other@tenant.invalid", "other-synthetic-input"));
        Assert.Equal(401, response.Status);
        AssertNoTokens(response.Body);
    }

    [Fact]
    public async Task AlreadyCancelledRequestNeverDispatches()
    {
        using var host = new Routes();
        var endpoint = host.Map();
        await host.Cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Invoke(endpoint, Request("north")));
        Assert.Empty(host.Mediator.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDuringDispatchWinsEvenIfTheMediatorCompletes(bool returnsValue)
    {
        using var host = new Routes { CancelDuringSend = true, Result = returnsValue ? Reply : null };
        var endpoint = host.Map();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.Invoke(endpoint, Request("north")));
        host.AssertSent(FullCommand());
    }

    [Theory]
    [InlineData(typeof(GhaylUser), "GhaylUser")]
    [InlineData(typeof(GhaylRole), "GhaylRole")]
    [InlineData(typeof(GhaylRoleClaim), "GhaylRoleClaim")]
    public void StoredNameIsAnExactStableIdentityDeclaration(Type identityType, string name)
    {
        Assert.NotNull(identityType.GetCustomAttribute<StoredNameAttribute>(inherit: false));
        Assert.Equal(name, StoredNameAttribute.For(identityType));
    }

    [Fact]
    public void UserFolderIsStable() => Assert.Equal("ghayluser", StorageUploadKeys.FolderFor<GhaylUser>());

    [Fact]
    public void RoleFolderIsStable() => Assert.Equal("ghaylrole", StorageUploadKeys.FolderFor<GhaylRole>());

    [Fact]
    public void RoleClaimFolderIsStable() => Assert.Equal("ghaylroleclaim", StorageUploadKeys.FolderFor<GhaylRoleClaim>());

    private static GenerateTokenCommand FullCommand() => new("sample@tenant.invalid", "synthetic-input", "007054");

    private static IConfigurationRoot Settings(params (string Key, string Value)[] pairs) =>
        new ConfigurationBuilder().AddInMemoryCollection(pairs.ToDictionary(p => p.Key, p => (string?)p.Value)).Build();

    private static IConfigurationRoot AllowList(params string[] names) =>
        Settings(names.Select((name, i) => (Allowed + i, name)).ToArray());

    private static void AssertRegistrationFailure(IConfiguration configuration)
    {
        using var host = new Routes(configuration);
        var error = Assert.Throws<InvalidOperationException>(() => host.Map());
        Assert.DoesNotContain(Alternate, error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Marker, error.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(host.Mediator.ReceivedCalls());
    }

    private static HeaderDictionary Request(
        string tenant, string? app = null, string? alternate = null, string alternateValue = Marker)
    {
        var headers = new HeaderDictionary { ["tenant"] = tenant };
        if (app is not null)
        {
            headers["x-GhAyL-aPp"] = app;
        }
        if (alternate is not null)
        {
            headers[alternate] = alternateValue;
        }
        return headers;
    }

    private static async Task AssertRejected(Routes host, RouteEndpoint endpoint, HeaderDictionary headers, int status)
    {
        var response = await host.Invoke(endpoint, headers).ConfigureAwait(false);
        Assert.Empty(host.Mediator.ReceivedCalls());
        Assert.Equal(status, response.Status);
        AssertNoTokens(response.Body);
        Assert.DoesNotContain(Marker, response.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Alternate, response.Body, StringComparison.OrdinalIgnoreCase);
        foreach (var header in headers.Keys)
        {
            if (header.StartsWith("X-", StringComparison.OrdinalIgnoreCase))
            {
                Assert.DoesNotContain(header, response.Body, StringComparison.OrdinalIgnoreCase);
            }
        }
        using var json = JsonDocument.Parse(response.Body);
        var problem = json.RootElement;
        Assert.Equal(status, problem.GetProperty("status").GetInt32());
        Assert.Equal(status == 403 ? "Error.AppBoundary" : "Error.BadRequest", problem.GetProperty("title").GetString());
        if (status == 403)
        {
            Assert.Equal("Error.AppBoundary.Detail", problem.GetProperty("detail").GetString());
        }
    }

    private static void AssertNoTokens(string body)
    {
        Assert.DoesNotContain(Reply.AccessToken, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Reply.RefreshToken, body, StringComparison.Ordinal);
    }

    private static async Task AssertAccepted(Routes host, RouteEndpoint endpoint, HeaderDictionary headers)
    {
        var response = await host.Invoke(endpoint, headers).ConfigureAwait(false);
        host.AssertSent(FullCommand());
        Assert.Equal(200, response.Status);
        Assert.StartsWith("application/json", response.ContentType, StringComparison.OrdinalIgnoreCase);
        using var json = JsonDocument.Parse(response.Body);
        var body = json.RootElement;
        Assert.Equal(Reply.AccessToken, body.GetProperty("accessToken").GetString());
        Assert.Equal(Reply.RefreshToken, body.GetProperty("refreshToken").GetString());
        Assert.Equal(Reply.RefreshTokenExpiresAt, body.GetProperty("refreshTokenExpiresAt").GetDateTime());
        Assert.Equal(Reply.AccessTokenExpiresAt, body.GetProperty("accessTokenExpiresAt").GetDateTime());
    }

    private sealed record Response(int Status, string? ContentType, string Body);

    private sealed record BodyDetection(bool CanHaveBody) : IHttpRequestBodyDetectionFeature;

    // Only endpoint construction and RequestDelegate execution are needed. No server is started.
    private sealed class Routes : IEndpointRouteBuilder, IDisposable
    {
        private readonly ServiceProvider _services;
        public IServiceProvider ServiceProvider => _services;
        public ICollection<EndpointDataSource> DataSources { get; } = [];
        public IMediator Mediator { get; } = Substitute.For<IMediator>();
        public CancellationTokenSource Cancellation { get; } =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        public TokenResponse? Result { get; set; } = Reply;
        public bool CancelDuringSend { get; init; }

        public Routes(IConfiguration? configuration = null, string? activeId = null, string identifier = "selected")
        {
            Mediator.ReturnsForAll<ValueTask<TokenResponse>>(_ => DispatchAsync());
            var localizer = Substitute.For<IStringLocalizer<SharedResources>>();
            localizer[Arg.Any<string>()].Returns(c => new LocalizedString(c.ArgAt<string>(0), c.ArgAt<string>(0)));
            localizer[Arg.Any<string>(), Arg.Any<object[]>()]
                .Returns(c => new LocalizedString(c.ArgAt<string>(0), c.ArgAt<string>(0)));
            var services = new ServiceCollection();
            var environment = Substitute.For<IHostEnvironment>();
            environment.ApplicationName.Returns("Identity.Tests");
            services.AddLogging().AddRouting().AddSingleton(Mediator).AddSingleton(localizer);
            services.AddSingleton(environment).AddEndpointsApiExplorer();
            services.AddSingleton<EndpointDataSource>(_ => new CompositeEndpointDataSource(DataSources));
            if (configuration is not null)
            {
                services.AddSingleton(configuration);
            }
            if (activeId is not null)
            {
                var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
                accessor.MultiTenantContext.TenantInfo.Returns(new AppTenantInfo(activeId, identifier));
                services.AddSingleton(accessor);
            }
            _services = services.BuildServiceProvider();
        }

        private async ValueTask<TokenResponse> DispatchAsync()
        {
            if (CancelDuringSend)
            {
                await Cancellation.CancelAsync().ConfigureAwait(false);
            }
            return Result!;
        }

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);

        public RouteEndpoint Map()
        {
            var group = this.MapGroup("/api/v1/identity").RequireRateLimiting("auth");
            RouteHandlerBuilder mapped = group.MapGenerateTokenEndpoint();
            Assert.NotNull(mapped);
            return Assert.Single(DataSources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>());
        }

        public async Task<Response> Invoke(
            RouteEndpoint endpoint, HeaderDictionary headers, string body = Payload, string contentType = "application/json")
        {
            using var input = new MemoryStream(Encoding.UTF8.GetBytes(body));
            using var output = new MemoryStream();
            var context = new DefaultHttpContext
            {
                RequestServices = ServiceProvider,
                RequestAborted = Cancellation.Token
            };
            context.SetEndpoint(endpoint);
            context.Request.Method = "POST";
            context.Request.Path = Path;
            context.Request.ContentType = contentType;
            context.Request.ContentLength = input.Length;
            context.Request.Body = input;
            context.Features.Set<IHttpRequestBodyDetectionFeature>(new BodyDetection(input.Length != 0));
            foreach (var (key, value) in headers)
            {
                context.Request.Headers[key] = value;
            }
            context.Response.Body = output;
            await endpoint.RequestDelegate!(context).ConfigureAwait(false);
            return new Response(context.Response.StatusCode, context.Response.ContentType, Encoding.UTF8.GetString(output.ToArray()));
        }

        public void AssertSent(GenerateTokenCommand expected)
        {
            var call = Assert.Single(Mediator.ReceivedCalls());
            Assert.Equal(nameof(IMediator.Send), call.GetMethodInfo().Name);
            Assert.Collection(call.GetArguments(),
                value => Assert.Equal(expected, Assert.IsType<GenerateTokenCommand>(value)),
                value => Assert.Equal(Cancellation.Token, Assert.IsType<CancellationToken>(value)));
        }

        public void Dispose()
        {
            _services.Dispose();
            Cancellation.Dispose();
        }
    }
}
