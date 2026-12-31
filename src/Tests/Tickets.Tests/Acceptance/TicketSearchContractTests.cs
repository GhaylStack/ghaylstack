using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Tickets;
using GhaylStack.Modules.Tickets.Contracts.Authorization;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.SearchTickets;
using Mediator;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;
using Page = GhaylStack.Framework.Shared.Persistence.PagedResponse<GhaylStack.Modules.Tickets.Contracts.Dtos.TicketDto>;

namespace GhaylStack.Tests.Tickets.Acceptance;

public sealed class TicketSearchContractTests
{
    private const string View = "Permissions.Tickets.View";
    private const string Reporter = "10000000-0000-4000-a000-000000000001";
    private const string Assignee = "10000000-0000-4000-a000-000000000002";
    private const string GroupPath = "/api/v1/tickets";
    private const string RelativePath = "/tickets";

    [Theory]
    [InlineData(false, "/tickets")]
    [InlineData(true, "/api/v{version:apiVersion}/tickets")]
    public async Task Publishes_get_with_operation_and_group_authorization(bool module, string pattern)
    {
        using var host = new SearchHost(module);
        var route = host.Route;
        var metadata = route.Metadata;
        Assert.Equal(pattern, "/" + route.RoutePattern.RawText!.TrimStart('/'));
        Assert.Equal("SearchTickets", metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
        Assert.Equal("Search tickets", metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary);
        Assert.Equal(HttpMethods.Get, Assert.Single(metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods));
        Assert.Null(metadata.GetMetadata<IAllowAnonymous>());
        Assert.True(metadata.GetOrderedMetadata<IAuthorizeData>().Count >= (module ? 2 : 1));
        Assert.Equal(View, TicketsPermissions.Tickets.View);
        var permissions = metadata.GetOrderedMetadata<IRequiredPermissionMetadata>()
            .SelectMany(item => item.RequiredPermissions).Distinct(StringComparer.Ordinal);
        Assert.Equal(View, Assert.Single(permissions));
        if (module)
        {
            Assert.Contains("Tickets", metadata.GetRequiredMetadata<ITagsMetadata>().Tags);
        }
        else
        {
            Assert.Same(host.Marker, metadata.GetMetadata<ConventionMarker>());
        }

        var response = await host.RequestAsync();
        Assert.Equal(StatusCodes.Status200OK, response.Status);
        var selected = Assert.IsType<RouteEndpoint>(response.Endpoint);
        Assert.Equal(route.RoutePattern.RawText, selected.RoutePattern.RawText);
        Assert.Equal("SearchTickets", selected.Metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName);
        if (module)
        {
            Assert.Equal("1", response.SupportedVersions);
        }
        Assert.Equal(new SearchTicketsQuery { PageNumber = 1, PageSize = 20 }, host.SingleQuery());
    }

    [Theory]
    [InlineData("POST", "/tickets", 405)]
    [InlineData("GET", "/api/v1/tickets", 404)]
    [InlineData("GET", "/tickets/unrelated", 404)]
    public async Task Standalone_registration_accepts_only_its_relative_get(string method, string path, int status)
    {
        using var host = new SearchHost();
        var response = await host.RequestAsync(method: method, path: path);
        Assert.Equal(status, response.Status);
        host.AssertNoDispatch();
    }

    [Fact]
    public async Task An_unregistered_version_cannot_reach_the_v1_query()
    {
        using var host = new SearchHost(module: true);
        var response = await host.RequestAsync(path: "/api/v2/tickets");
        Assert.True(response.Status is StatusCodes.Status400BadRequest or StatusCodes.Status404NotFound);
        host.AssertNoDispatch();
    }

    [Theory]
    [InlineData(false, null, 401)]
    [InlineData(true, null, 401)]
    [InlineData(false, Reporter, 403)]
    [InlineData(true, Reporter, 403)]
    [InlineData(false, Assignee, 403)]
    [InlineData(true, Assignee, 403)]
    public async Task Authentication_and_view_are_required_before_binding(bool module, string? subject, int expected)
    {
        using var host = new SearchHost(module);
        var filters = $"?reporterUserId={Reporter}&assignedToUserId={Assignee}&permission={View}";
        foreach (var query in new[] { filters, filters + "&pageNumber=invalid" })
        {
            var response = await host.RequestAsync(query, subject);
            Assert.Equal(expected, response.Status);
            Assert.Empty(response.Body);
            host.AssertNoDispatch();
        }
    }

    [Fact]
    public async Task Omissions_produce_fresh_queries_and_return_the_empty_page()
    {
        using var host = new SearchHost();
        var page = new Page { Items = [], PageNumber = 8, PageSize = 11, TotalCount = 0, TotalPages = 0 };
        host.Reply = _ => ValueTask.FromResult(page);
        var first = await host.RequestAsync();
        AssertPage(first, page);
        var defaults = new SearchTicketsQuery
        {
            Search = null, OverdueOnly = false, Status = null, Priority = null,
            AssignedToUserId = null, ReporterUserId = null, PageNumber = 1, PageSize = 20,
            SortBy = null, SortDir = null
        };
        Assert.Equal(defaults, host.SingleQuery());
        var second = await host.RequestAsync("?tenantId=untrusted&userId=ignored&departmentId=ignored");
        AssertPage(second, page);
        Assert.Equal(2, host.Mediator.ReceivedCalls().Count());
        Assert.Equal(defaults, host.Dispatches[1].Query);
        Assert.NotSame(host.Dispatches[0].Query, host.Dispatches[1].Query);
        using var body = JsonDocument.Parse(second.Body);
        Assert.True(body.RootElement.GetProperty("hasPrevious").GetBoolean());
        Assert.False(body.RootElement.GetProperty("hasNext").GetBoolean());
    }

    [Fact]
    public async Task Decoded_filters_and_request_token_reach_one_awaited_send_and_the_exact_page_is_written()
    {
        using var host = new SearchHost();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pending = new TaskCompletionSource<Page>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Reply = _ => new ValueTask<Page>(pending.Task);
        const string search = "  بريد %_ + &/?  ";
        var request = host.RequestAsync($"?search={Uri.EscapeDataString(search)}&overdueOnly=true" +
            $"&status=InProgress&priority=Critical&assignedToUserId={Assignee}&reporterUserId={Reporter}" +
            "&pageNumber=7&pageSize=200&sortBy=%20Unknown.Field%20&sortDir=aSc", token: source.Token);
        await host.AssertPendingAsync(request);
        Assert.Equal(new SearchTicketsQuery
        {
            Search = search,
            OverdueOnly = true,
            Status = TicketStatus.InProgress,
            Priority = TicketPriority.Critical,
            AssignedToUserId = Guid.Parse(Assignee),
            ReporterUserId = Guid.Parse(Reporter),
            PageNumber = 7,
            PageSize = 200,
            SortBy = " Unknown.Field ",
            SortDir = "aSc"
        }, host.SingleQuery(source.Token));

        var instant = new DateTime(2026, 12, 1, 11, 30, 0, DateTimeKind.Utc);
        var ticket = new TicketDto(Guid.NewGuid(), "T-203", "إشعار", null, TicketStatus.Resolved,
            TicketPriority.High, Guid.Parse(Reporter), Guid.Parse(Assignee), "fixed", instant, null,
            instant.AddHours(3), null, 17, Category: "Support",
            Sla: new TicketSlaDto(Guid.NewGuid(), 4, Guid.NewGuid(),
                [new SlaTargetDto("Response", instant, null, "Breached", instant, "Pending", null)]));
        var page = new Page
        {
            Items = [ticket],
            PageNumber = 4,
            PageSize = 10,
            TotalCount = 3_000_000_003L,
            TotalPages = 300_000_001
        };
        pending.SetResult(page);
        var response = await request.WaitAsync(TimeSpan.FromSeconds(10), source.Token);
        AssertPage(response, page);
        using var body = JsonDocument.Parse(response.Body);
        var item = body.RootElement.GetProperty("items")[0];
        Assert.Equal("Resolved", item.GetProperty("status").GetString());
        Assert.Equal("High", item.GetProperty("priority").GetString());
        host.SingleQuery(source.Token);
    }

    [Theory]
    [InlineData(-3, -1)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 200)]
    [InlineData(3, 201)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(int.MinValue, int.MinValue)]
    public async Task All_bound_integers_and_zero_filters_survive_dispatch(int number, int size)
    {
        using var host = new SearchHost();
        var response = await host.RequestAsync(string.Create(CultureInfo.InvariantCulture,
            $"?pageNumber={number}&pageSize={size}&overdueOnly=false&status=0&priority=0&assignedToUserId={Guid.Empty}&reporterUserId={Guid.Empty}"));
        Assert.Equal(StatusCodes.Status200OK, response.Status);
        Assert.Equal(new SearchTicketsQuery
        {
            OverdueOnly = false, Status = TicketStatus.Open, Priority = TicketPriority.Low,
            AssignedToUserId = Guid.Empty, ReporterUserId = Guid.Empty, PageNumber = number, PageSize = size
        }, host.SingleQuery());
    }

    [Theory]
    [InlineData("?pageSize=201", 1, 201)]
    [InlineData("?pageNumber=-11", -11, 20)]
    public async Task Paging_defaults_are_independent_and_search_is_not_a_storage_column(
        string paging, int expectedNumber, int expectedSize)
    {
        using var host = new SearchHost();
        var search = new string('x', 4097);
        var response = await host.RequestAsync($"{paging}&search={search}");
        Assert.Equal(StatusCodes.Status200OK, response.Status);
        Assert.Equal(new SearchTicketsQuery
        {
            Search = search, PageNumber = expectedNumber, PageSize = expectedSize
        }, host.SingleQuery());
    }

    [Theory]
    [InlineData("?search=&sortBy=&sortDir=", "", "", "")]
    [InlineData("?search=one&search=two&sortBy=tItLe&sortDir=%20DeSc%20", "one,two", "tItLe", " DeSc ")]
    [InlineData("?SEARCH=+%20&sortBy=number&SortDir=asc", "  ", "number", "asc")]
    public async Task String_binding_preserves_empty_repeated_and_mixed_case_values(
        string query, string search, string field, string direction)
    {
        using var host = new SearchHost();
        var response = await host.RequestAsync(query);
        Assert.Equal(StatusCodes.Status200OK, response.Status);
        Assert.Equal(new SearchTicketsQuery
        {
            Search = search, SortBy = field, SortDir = direction, PageNumber = 1, PageSize = 20
        }, host.SingleQuery());
    }

    [Theory]
    [InlineData("?status=3&priority=1", TicketStatus.Closed, TicketPriority.Medium)]
    [InlineData("?status=17&priority=-1", (TicketStatus)17, (TicketPriority)(-1))]
    [InlineData("?status=Resolved&priority=High", TicketStatus.Resolved, TicketPriority.High)]
    public async Task The_scalar_binder_controls_enum_parsing(string query, TicketStatus status, TicketPriority priority)
    {
        using var host = new SearchHost();
        var response = await host.RequestAsync(query);
        Assert.Equal(StatusCodes.Status200OK, response.Status);
        Assert.Equal(new SearchTicketsQuery
        {
            Status = status, Priority = priority, PageNumber = 1, PageSize = 20
        }, host.SingleQuery());
    }

    [Theory]
    [InlineData("?overdueOnly=1")]
    [InlineData("?overdueOnly=")]
    [InlineData("?status=unknown")]
    [InlineData("?status=resolved")]
    [InlineData("?status=")]
    [InlineData("?priority=urgent")]
    [InlineData("?priority=hIgH")]
    [InlineData("?priority=")]
    [InlineData("?assignedToUserId=not-a-guid")]
    [InlineData("?assignedToUserId=")]
    [InlineData("?reporterUserId=123")]
    [InlineData("?reporterUserId=")]
    [InlineData("?pageNumber=2147483648")]
    [InlineData("?pageNumber=")]
    [InlineData("?pageSize=-2147483649")]
    [InlineData("?pageSize=")]
    [InlineData("?pageSize=1&pageSize=2")]
    [InlineData("?overdueOnly=true&overdueOnly=false")]
    public async Task Bad_scalar_returns_400_without_dispatch(string query)
    {
        using var host = new SearchHost();
        var response = await host.RequestAsync(query);
        Assert.Equal(StatusCodes.Status400BadRequest, response.Status);
        Assert.IsNotType<Ok<Page>>(response.Result);
        Assert.Empty(response.Body);
        host.AssertNoDispatch();
    }

    [Fact]
    public async Task Asynchronous_failure_reaches_the_pipeline_unchanged()
    {
        using var host = new SearchHost();
        var pending = new TaskCompletionSource<Page>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Reply = _ => new ValueTask<Page>(pending.Task);
        var request = host.RequestAsync();
        await host.AssertPendingAsync(request);
        var error = new InvalidOperationException("Synthetic read failure");
        pending.SetException(error);
        var observed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            request.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Same(error, observed);
        Assert.Equal(0, host.Written);
        host.SingleQuery();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Request_cancellation_cannot_become_a_successful_page(bool alreadyCancelled)
    {
        using var host = new SearchHost();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pending = new TaskCompletionSource<Page>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Reply = token => new ValueTask<Page>(pending.Task.WaitAsync(token));
        if (alreadyCancelled)
        {
            await source.CancelAsync();
        }
        var request = host.RequestAsync(token: source.Token);
        if (!alreadyCancelled)
        {
            await host.AssertPendingAsync(request);
            host.SingleQuery(source.Token);
            await source.CancelAsync();
        }
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            request.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(source.Token, error.CancellationToken);
        Assert.Equal(0, host.Written);
        if (alreadyCancelled && host.Dispatches.Count == 0)
        {
            host.AssertNoDispatch();
            return;
        }
        host.SingleQuery(source.Token);
    }

    private static void AssertPage(Response response, Page expected)
    {
        Assert.Equal(StatusCodes.Status200OK, response.Status);
        Assert.StartsWith("application/json", response.ContentType, StringComparison.OrdinalIgnoreCase);
        Assert.Same(expected, Assert.IsType<Ok<Page>>(response.Result).Value);
        Assert.True(JsonNode.DeepEquals(
            JsonSerializer.SerializeToNode(expected, JsonSerializerOptions.Web), JsonNode.Parse(response.Body)));
    }

    private sealed record ConventionMarker(string Name);
    private sealed record Subject(string Id);
    private sealed record Response(int Status, string? ContentType, byte[] Body, object? Result,
        Endpoint? Endpoint, string SupportedVersions);

    // DefaultHttpContext has no server to invoke header callbacks registered by API versioning.
    private sealed class ResponseFeature : HttpResponseFeature
    {
        private readonly Stack<(Func<object, Task> Callback, object State)> _callbacks = new();

        public override void OnStarting(Func<object, Task> callback, object state) => _callbacks.Push((callback, state));

        public async Task FlushHeadersAsync()
        {
            while (_callbacks.TryPop(out var entry))
            {
                await entry.Callback(entry.State).ConfigureAwait(false);
            }
        }
    }

    // The test scheme only supplies an identity. Grants belong to the local authorization policy.
    private sealed class TestScheme(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Context.Features.Get<Subject>() is not { } subject)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, subject.Id)], Scheme.Name);
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }

    private sealed class SearchHost : IDisposable
    {
        private const string Viewer = "10000000-0000-4000-a000-000000000003";
        private readonly DiagnosticListener _listener = new("TicketSearchAcceptance");
        private readonly ServiceProvider _services;
        private readonly RequestDelegate _pipeline;
        private readonly string _path;
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private MemoryStream? _active;
        public long Written { get; private set; }
        public RouteEndpoint Route { get; }
        public ConventionMarker Marker { get; } = new("Search convention");
        public IMediator Mediator { get; } = Substitute.For<IMediator>();
        public List<(SearchTicketsQuery Query, CancellationToken Token)> Dispatches { get; } = [];
        public Func<CancellationToken, ValueTask<Page>> Reply { get; set; } = _ =>
            ValueTask.FromResult(new Page { Items = [], PageNumber = 1, PageSize = 20, TotalCount = 0, TotalPages = 0 });

        public SearchHost(bool module = false)
        {
            _path = module ? GroupPath : RelativePath;
            Mediator.ReturnsForAll<ValueTask<Page>>(call =>
            {
                var token = call.ArgAt<CancellationToken>(1);
                Dispatches.Add((call.ArgAt<SearchTicketsQuery>(0), token));
                _entered.TrySetResult();
                return Reply(token);
            });
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddRouting();
            services.AddSingleton(_listener);
            services.AddSingleton<DiagnosticSource>(_listener);
            services.AddSingleton(Mediator);
            services.AddTransient(provider => new TestScheme(
                provider.GetRequiredService<IOptionsMonitor<AuthenticationSchemeOptions>>(),
                provider.GetRequiredService<ILoggerFactory>(), provider.GetRequiredService<UrlEncoder>()));
            services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestScheme>("Test", _ => { });
            services.AddAuthorization(options => options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser().RequireAssertion(HasEndpointGrants).Build());
            if (module)
            {
                services.AddApiVersioning();
            }
            _services = services.BuildServiceProvider(validateScopes: true);
            var app = new ApplicationBuilder(_services);
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            IEndpointRouteBuilder? routes = null;
            app.UseEndpoints(endpoints =>
            {
                routes = endpoints;
                if (module)
                {
                    new TicketsModule().MapEndpoints(endpoints);
                    return;
                }
                BindRegistration()(endpoints).WithMetadata(Marker).AddEndpointFilter(async (context, next) =>
                {
                    var result = await next(context).ConfigureAwait(false);
                    context.HttpContext.Items[Marker] = result;
                    return result;
                });
            });
            _pipeline = app.Build();
            Route = routes!.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
                .Single(route => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "SearchTickets");
        }

        private static Func<IEndpointRouteBuilder, RouteHandlerBuilder> BindRegistration()
        {
            var mapping = typeof(SearchTicketsEndpoint).GetMethod("MapSearchTicketsEndpoint",
                BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly,
                binder: null, types: [typeof(IEndpointRouteBuilder)], modifiers: null);
            Assert.NotNull(mapping);
            Assert.True(mapping.IsAssembly);
            Assert.Equal("endpoints", Assert.Single(mapping.GetParameters()).Name);
            Assert.Equal(typeof(RouteHandlerBuilder), mapping.ReturnType);
            return mapping.CreateDelegate<Func<IEndpointRouteBuilder, RouteHandlerBuilder>>();
        }

        private static bool HasEndpointGrants(AuthorizationHandlerContext context)
        {
            if (context.Resource is not HttpContext http || http.GetEndpoint() is not { } endpoint)
            {
                return false;
            }
            string[] grants = context.User.FindFirstValue(ClaimTypes.NameIdentifier) switch
            {
                Viewer => [View],
                Assignee => ["Permissions.Tickets.Create", "Permissions.Tickets.Respond",
                    "Permissions.Tickets.Assign", "Permissions.Tickets.Comment", "Permissions.Tickets.ManageSla"],
                _ => []
            };
            var required = endpoint.Metadata.GetOrderedMetadata<IRequiredPermissionMetadata>()
                .SelectMany(item => item.RequiredPermissions).Distinct(StringComparer.Ordinal).ToArray();
            return required.Length > 0 && required.All(permission => grants.Contains(permission, StringComparer.Ordinal));
        }

        public async Task<Response> RequestAsync(string query = "", string? subject = Viewer,
            string method = "GET", string? path = null, CancellationToken? token = null)
        {
            using var scope = _services.CreateScope();
            using var stream = new MemoryStream();
            var http = new DefaultHttpContext
            {
                RequestServices = scope.ServiceProvider,
                RequestAborted = token ?? TestContext.Current.CancellationToken
            };
            var feature = new ResponseFeature();
            http.Features.Set<IHttpResponseFeature>(feature);
            if (subject is not null)
            {
                http.Features.Set(new Subject(subject));
            }
            http.Request.Method = method;
            http.Request.Path = path ?? _path;
            http.Request.QueryString = new QueryString(query);
            http.Response.Body = stream;
            _active = stream;
            try
            {
                await _pipeline(http).ConfigureAwait(false);
                await feature.FlushHeadersAsync().ConfigureAwait(false);
                return new Response(http.Response.StatusCode, http.Response.ContentType, stream.ToArray(),
                    http.Items[Marker], http.GetEndpoint(), http.Response.Headers["api-supported-versions"].ToString());
            }
            finally
            {
                Written = stream.Length;
                _active = null;
            }
        }

        public async Task AssertPendingAsync(Task<Response> request)
        {
            var first = await Task.WhenAny(_entered.Task, request)
                .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(false);
            Assert.Same(_entered.Task, first);
            Assert.False(request.IsCompleted);
            Assert.NotNull(_active);
            Assert.Equal(0, _active.Length);
        }

        public SearchTicketsQuery SingleQuery(CancellationToken? token = null)
        {
            Assert.Single(Mediator.ReceivedCalls());
            var call = Assert.Single(Dispatches);
            Assert.Equal(token ?? TestContext.Current.CancellationToken, call.Token);
            return call.Query;
        }

        public void AssertNoDispatch()
        {
            Assert.Empty(Mediator.ReceivedCalls());
            Assert.Empty(Dispatches);
        }

        public void Dispose()
        {
            _services.Dispose();
            _listener.Dispose();
        }
    }
}
