using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Primitives;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace Identity.Tests.Acceptance;

public sealed class ClientHintBoundaryTests
{
    private const string Primary = GenerateTokenEndpoint.AppHeader;
    private const string Secondary = "X-Portal-App";
    private const string Other = "X-Partner-App";
    private const string Selection = "Identity:Compatibility:AppHintHeader";

    [Fact]
    public void Standalone_mapping_exposes_one_named_anonymous_post()
    {
        using var exchange = new Exchange(null, null);
        var route = exchange.Route;
        Assert.Equal("/token/issue", route.RoutePattern.RawText);
        Assert.Equal("IssueJwtTokens", route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
        Assert.NotNull(route.Metadata.GetMetadata<IAllowAnonymous>());
        var methods = route.Metadata.GetMetadata<IHttpMethodMetadata>();
        Assert.NotNull(methods);
        Assert.Equal("POST", Assert.Single(methods.HttpMethods));
        Assert.NotNull(route.RequestDelegate);
        Assert.Equal(GenerateTokenEndpoint.GhaylAppHeader, Primary);
    }

    [Theory]
    [InlineData("organization", "root", "dashboard", null)]
    [InlineData("organization", "root", null, "dashboard")]
    [InlineData("organization", "root", "DASHBOARD", "dashboard")]
    [InlineData("organization", "root", " ", "dashboard")]
    [InlineData("root", "organization", " dAsHbOaRd ", null)]
    [InlineData("root", null, null, " DASHBOARD ")]
    [InlineData("root", null, "dashboard", " ")]
    public async Task Either_root_id_blocks_dashboard_before_dispatch(
        string submitted, string? resolved, string? primary, string? secondary)
    {
        using var exchange = new Exchange(Inferred(), resolved);
        await exchange.IssueAsync(submitted, primary, secondary);
        exchange.AssertProblem(403);
    }

    [Theory]
    [InlineData("root", "dashboard", "admin")]
    [InlineData("root", "admin", "dashboard")]
    [InlineData("root", "dashboard,admin", null)]
    [InlineData("root", null, "admin,dashboard")]
    [InlineData("root", "dashboard,", "dashboard")]
    [InlineData("root", "dashboard", ",dashboard")]
    [InlineData("organization", "admin", "dashboard")]
    [InlineData("", "dashboard", null)]
    [InlineData("  ", null, "dashboard")]
    [InlineData("root,organization", "dashboard", null)]
    [InlineData("root,", null, null)]
    public async Task Malformed_or_ambiguous_input_precedes_boundary_denial(
        string tenant, string? primary, string? secondary)
    {
        using var exchange = new Exchange(Inferred(), "root");
        await exchange.IssueAsync(tenant, primary, secondary);
        exchange.AssertProblem(400);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Repeated_header_lines_are_ambiguous_even_when_values_agree(bool canonical)
    {
        using var exchange = new Exchange(Inferred(), "root");
        exchange.Context.Request.Headers[canonical ? Primary : Secondary] =
            new StringValues(["dashboard", "dashboard"]);
        await exchange.IssueAsync("root");
        exchange.AssertProblem(400);
    }

    [Fact]
    public async Task Missing_tenant_fails_even_if_framework_binding_runs_before_the_handler()
    {
        using var exchange = new Exchange(Inferred(), "organization");
        await exchange.IssueAsync(null, "admin");
        exchange.AssertNoDispatch();
        Assert.Equal(400, exchange.Context.Response.StatusCode);
    }

    [Theory]
    [InlineData("north", "", null)]
    [InlineData("", "north", null)]
    [InlineData("north", "", "dashboard")]
    [InlineData("root", "root", "admin")]
    [InlineData("root", "north", null)]
    [InlineData("north", "  ", "dashboard")]
    public async Task Credential_dispatch_requires_a_single_tenant_field(
        string first, string second, string? application)
    {
        using var exchange = new Exchange(Inferred(), "root");
        exchange.Context.Request.Headers["tenant"] = new StringValues([first, second]);
        await exchange.IssueAsync(null, application);
        exchange.AssertProblem(400);
    }

    [Theory]
    [InlineData("organization", "root", "admin", null)]
    [InlineData("organization", "root", null, "admin")]
    [InlineData("root", "organization", "admin", null)]
    [InlineData("root", null, "admin", null)]
    [InlineData("root", "root", "admin", "AdMiN")]
    [InlineData("root", null, null, "ADMIN")]
    [InlineData("organization", "organization", "dashboard", null)]
    [InlineData("organization", "organization", null, "dashboard")]
    [InlineData("root", "root", null, null)]
    [InlineData("root", "root", "unrecognized", null)]
    [InlineData("root", null, null, null)]
    public async Task Admitted_requests_preserve_the_command_token_and_full_response(
        string submitted, string? resolved, string? primary, string? secondary)
    {
        using var exchange = new Exchange(Inferred(), resolved);
        await exchange.IssueAsync(submitted, primary, secondary);
        await exchange.AssertSuccessAsync();
    }

    [Fact]
    public async Task Unconfigured_request_header_cannot_grant_or_deny_access()
    {
        using var admitted = new Exchange(Inferred(), "root");
        await admitted.IssueAsync("root", null, "dashboard", Other);
        await admitted.AssertSuccessAsync();

        using var denied = new Exchange(Inferred(), "root");
        await denied.IssueAsync("root", "dashboard", "admin", Other);
        denied.AssertProblem(403);
    }

    [Fact]
    public async Task Null_mediator_response_is_unauthorized_and_missing_second_factor_stays_null()
    {
        using var exchange = new Exchange(Inferred(), "root", issueTokens: false);
        await exchange.IssueAsync("root", "admin", includeCode: false);
        await exchange.AssertDispatchAsync();
        Assert.Equal(401, exchange.Context.Response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Canceled_requests_cannot_complete_normally(bool canceledBeforeRequest)
    {
        using var exchange = new Exchange(Inferred(), "root", cancelOnSend: !canceledBeforeRequest);
        if (canceledBeforeRequest)
        {
            exchange.Abort();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exchange.IssueAsync("root", "admin"));
        Assert.True(exchange.Context.RequestAborted.IsCancellationRequested);
        Assert.Equal(0, exchange.Context.Response.Body.Length);
        if (canceledBeforeRequest && !exchange.Dispatched)
        {
            exchange.AssertNoDispatch();
        }
        else
        {
            await exchange.AssertDispatchAsync();
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Primary)]
    [InlineData(Secondary)]
    public async Task No_secondary_is_inferred_without_both_names(string? onlyName)
    {
        var configuration = onlyName is null ? null : Settings(null, false, onlyName);
        using var exchange = new Exchange(configuration, "root");
        await exchange.IssueAsync("root", null, "dashboard");
        await exchange.AssertSuccessAsync();
    }

    [Fact]
    public async Task Inference_ignores_unrelated_headers_and_deduplicates_names_case_insensitively()
    {
        var configuration = Settings(null, false, "tenant", Primary.ToUpperInvariant(), "X-Trace",
            Secondary.ToUpperInvariant(), Secondary);
        using var exchange = new Exchange(configuration, "root");
        await exchange.IssueAsync("root", null, "dashboard");
        exchange.AssertProblem(403);
    }

    [Fact]
    public async Task Explicit_selection_wins_over_two_candidates_and_is_captured_per_mapping()
    {
        var configuration = Settings(Secondary.ToUpperInvariant(), false, Primary, Secondary, Other);
        using var first = new Exchange(configuration, "root");
        configuration[Selection] = Other;
        using var second = new Exchange(configuration, "root");

        await first.IssueAsync("root", null, "dashboard");
        first.AssertProblem(403);
        await second.IssueAsync("root", null, "dashboard");
        await second.AssertSuccessAsync();

        using var selected = new Exchange(configuration, "root");
        await selected.IssueAsync("root", null, "dashboard", Other);
        selected.AssertProblem(403);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(128)]
    public async Task Explicit_names_accept_both_length_limits_without_an_allowlist(int length)
    {
        string name = NameOfLength(length);
        using var exchange = new Exchange(Settings(name, false), "root");
        await exchange.IssueAsync("root", null, "dashboard", name);
        exchange.AssertProblem(403);
    }

    [Fact]
    public async Task Permissive_mode_accepts_an_explicit_hint_outside_the_list()
    {
        const string name = "x-Portal-93-aPp";
        using var exchange = new Exchange(Settings(name, true, Primary), "root");
        await exchange.IssueAsync("root", null, "dashboard", name.ToUpperInvariant());
        exchange.AssertProblem(403);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(Primary)]
    [InlineData("X-Portal--Web-App")]
    [InlineData("X-Portál-App")]
    [InlineData("X-Test_App-App")]
    [InlineData("X-Portal-App, X-Partner-App")]
    [InlineData("X-Portal-Client")]
    [InlineData("Y-Portal-App")]
    public void Invalid_explicit_selection_fails_registration_without_echoing_input(string name) =>
        AssertRejected(Settings(name, true));

    [Theory]
    [InlineData(6)]
    [InlineData(129)]
    public void Names_outside_length_limits_fail_registration(int length) =>
        AssertRejected(Settings(NameOfLength(length), true));

    [Fact]
    public void Registration_rejects_canonical_alias_ambiguity_and_disallowed_explicit_name()
    {
        AssertRejected(Settings(Primary.ToUpperInvariant(), true));
        AssertRejected(Settings(null, false, Primary, Secondary, Other));
        AssertRejected(Settings(Other, false, Primary, Secondary));
    }

    private static string NameOfLength(int length) => $"X-{new string('a', length - 6)}-App";

    private static IConfiguration Inferred() => Settings(null, false, Primary, Secondary);

    private static IConfiguration Settings(string? selected, bool allowAll, params string[] names)
    {
        var values = new Dictionary<string, string?> { ["CorsOptions:AllowAll"] = allowAll.ToString() };
        if (selected is not null)
        {
            values[Selection] = selected;
        }

        for (int i = 0; i < names.Length; i++)
        {
            values[$"CorsOptions:AllowedHeaders:{i}"] = names[i];
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static void AssertRejected(IConfiguration configuration)
    {
        using var services = new ServiceCollection().AddLogging().AddRouting()
            .AddSingleton(configuration).BuildServiceProvider();
        var error = Assert.Throws<InvalidOperationException>(() => Map(services));
        Assert.Equal(Selection, error.Message);
    }

    private static RouteEndpoint Map(IServiceProvider services)
    {
        var routes = new Routes(services);
        routes.MapGenerateTokenEndpoint();
        return Assert.Single(routes.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>());
    }

    private sealed class Routes(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider => services;
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(services);
    }

    private sealed class BodyFeature : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private sealed class Exchange : IDisposable
    {
        private static readonly string SyntheticPassword = Guid.NewGuid().ToString("N");
        private readonly ServiceProvider _services;
        private readonly IMediator _mediator = Substitute.For<IMediator>();
        private readonly CancellationTokenSource _abort =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        private readonly TokenResponse _tokens = new(
            Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"),
            new DateTime(2031, 5, 2, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2031, 4, 2, 10, 0, 0, DateTimeKind.Utc));
        private readonly MemoryStream _output = new();
        private GenerateTokenCommand? _expected;

        public RouteEndpoint Route { get; }
        public DefaultHttpContext Context { get; } = new();
        public bool Dispatched => _mediator.ReceivedCalls().Any();

        public Exchange(IConfiguration? configuration, string? resolved, bool issueTokens = true, bool cancelOnSend = false)
        {
            var services = new ServiceCollection().AddLogging().AddRouting();
            if (configuration is not null)
            {
                services.AddSingleton(configuration);
            }

            if (resolved is not null)
            {
                var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
                // An opposite identifier makes an accidental lookup by Identifier observable.
                accessor.MultiTenantContext.TenantInfo.Returns(
                    new AppTenantInfo(resolved, resolved == "root" ? "organization" : "root"));
                services.AddSingleton(accessor);
            }

            var localizer = Substitute.For<IStringLocalizer<SharedResources>>();
            localizer[Arg.Any<string>()].Returns(call => Localized(call.Arg<string>()));
            localizer[Arg.Any<string>(), Arg.Any<object[]>()].Returns(call => Localized(call.Arg<string>()));
            services.AddSingleton(localizer);
            _mediator.ReturnsForAll<ValueTask<TokenResponse>>(call =>
            {
                var token = call.Arg<CancellationToken>();
                if (cancelOnSend)
                {
                    return CancelAsync(token);
                }

                token.ThrowIfCancellationRequested();
                return issueTokens ? ValueTask.FromResult(_tokens) : default;
            });
            services.AddSingleton(_mediator);
            _services = services.BuildServiceProvider();
            Route = Map(_services);
            Context.RequestServices = _services;
            Context.RequestAborted = _abort.Token;
            Context.Features.Set<IHttpRequestBodyDetectionFeature>(new BodyFeature());
            Context.Response.Body = _output;
        }

        private static LocalizedString Localized(string key) => new(key, $"translated/{key}");

        private async ValueTask<TokenResponse> CancelAsync(CancellationToken cancellationToken)
        {
            await Task.Yield();
            Abort();
            cancellationToken.ThrowIfCancellationRequested();
            return _tokens;
        }

        public void Abort() => _abort.Cancel();

        public Task IssueAsync(string? tenant, string? primary = null, string? secondary = null,
            string header = Secondary, bool includeCode = true)
        {
            const string email = "member@example.test";
            var password = SyntheticPassword;
            _expected = new GenerateTokenCommand(email, password, includeCode ? "042861" : null);
            var payload = includeCode
                ? JsonSerializer.SerializeToUtf8Bytes(new { email, password, twoFactorCode = _expected.TwoFactorCode })
                : JsonSerializer.SerializeToUtf8Bytes(new { email, password });
            var request = Context.Request;
            request.Method = HttpMethods.Post;
            request.Path = "/token/issue";
            request.ContentType = "application/json";
            request.ContentLength = payload.Length;
            request.Body = new MemoryStream(payload);
            if (tenant is not null)
            {
                request.Headers["tenant"] = tenant;
            }

            if (primary is not null)
            {
                request.Headers[Primary] = primary;
            }

            if (secondary is not null)
            {
                request.Headers[header] = secondary;
            }

            var handler = Route.RequestDelegate;
            Assert.NotNull(handler);
            return handler(Context);
        }

        public void AssertNoDispatch() => Assert.Empty(_mediator.ReceivedCalls());

        public async Task AssertDispatchAsync()
        {
            Assert.Single(_mediator.ReceivedCalls());
            Assert.NotNull(_expected);
            await _mediator.Received(1).Send(_expected, _abort.Token).ConfigureAwait(true);
        }

        public void AssertProblem(int status)
        {
            AssertNoDispatch();
            Assert.Equal(status, Context.Response.StatusCode);
            Assert.Equal("application/problem+json", Context.Response.ContentType?.Split(';')[0]);
            using var body = JsonDocument.Parse(_output.ToArray());
            var problem = body.RootElement;
            Assert.Equal(status, problem.GetProperty("status").GetInt32());
            Assert.Equal(status == 400 ? "translated/Error.BadRequest" : "translated/Error.AppBoundary",
                problem.GetProperty("title").GetString());
            if (status == 403)
            {
                Assert.Equal("translated/Error.AppBoundary.Detail", problem.GetProperty("detail").GetString());
            }
        }

        public async Task AssertSuccessAsync()
        {
            await AssertDispatchAsync().ConfigureAwait(true);
            Assert.Equal(200, Context.Response.StatusCode);
            Assert.Equal("application/json", Context.Response.ContentType?.Split(';')[0]);
            using var body = JsonDocument.Parse(_output.ToArray());
            var result = body.RootElement;
            Assert.True(result.GetProperty("accessToken").ValueEquals(_tokens.AccessToken));
            Assert.True(result.GetProperty("refreshToken").ValueEquals(_tokens.RefreshToken));
            Assert.Equal(_tokens.RefreshTokenExpiresAt, result.GetProperty("refreshTokenExpiresAt").GetDateTime());
            Assert.Equal(_tokens.AccessTokenExpiresAt, result.GetProperty("accessTokenExpiresAt").GetDateTime());
        }

        public void Dispose()
        {
            _abort.Dispose();
            Context.Request.Body.Dispose();
            _output.Dispose();
            _services.Dispose();
        }
    }
}
