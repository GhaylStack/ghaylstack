using GhaylStack.Framework.Web.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace GhaylStack.Framework.Tests.Web.Operations;

public sealed class HttpOperationTests
{
    [Fact]
    public void ExplicitResponseTypesFollowInferredMetadataInDeclaredOrder()
    {
        using var app = WebApplication.CreateSlimBuilder().Build();
        IEndpointRouteBuilder routes = app;
        var route = routes.MapGet("/numbers", static () =>
            HttpReply.Ok(ValueTask.FromResult(Array.Empty<int>())));

        var mapped = route.DescribeOperation("Numbers", "List numbers", "Read a sequence.")
            .Reports<IEnumerable<int>>(200, 401, 403, 400);

        Assert.Same(route, mapped);
        var endpoint = Assert.Single(routes.DataSources.SelectMany(source => source.Endpoints));
        var metadata = endpoint.Metadata;
        Assert.Equal("Numbers", metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName);
        Assert.Equal("List numbers", metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary);
        Assert.Equal("Read a sequence.", metadata.GetMetadata<IEndpointDescriptionMetadata>()?.Description);

        var responses = metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>();
        Assert.Equal([200, 200, 401, 403, 400], responses.Select(response => response.StatusCode));
        Assert.Equal(typeof(int[]), responses[0].Type);
        Assert.Equal(typeof(IEnumerable<int>), responses[1].Type);
        Assert.Contains("application/json", responses[1].ContentTypes);
        Assert.Empty(responses[2].ContentTypes);
    }

    [Fact]
    public void ErasedReturnTypeDoesNotAddInferredJsonMetadata()
    {
        using var app = WebApplication.CreateSlimBuilder().Build();
        IEndpointRouteBuilder routes = app;
        routes.MapDelete("/entry", static () => HttpReply.Empty(ValueTask.FromResult(true)))
            .DescribeOperation("Remove", "Delete an entry")
            .Reports(204, 404);

        var metadata = Assert.Single(routes.DataSources.SelectMany(source => source.Endpoints)).Metadata;
        Assert.Null(metadata.GetMetadata<IEndpointDescriptionMetadata>());
        var responses = metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>();
        Assert.Equal([204, 404], responses.Select(response => response.StatusCode));
        Assert.All(responses, response => Assert.Empty(response.ContentTypes));
    }

    [Fact]
    public async Task NullValuesKeepTheirOkStatus()
    {
        var result = await HttpReply.Ok(ValueTask.FromResult<string?>(null)).ConfigureAwait(true);
        Assert.Equal(200, result.StatusCode);
        Assert.Null(result.Value);

        var erased = await HttpReply.Value(ValueTask.FromResult<string?>(null)).ConfigureAwait(true);
        Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(erased).StatusCode);
    }

    [Fact]
    public async Task CreatedKeepsTheProvidedRelativeLocationAndResource()
    {
        var item = new { Id = 7 };
        var created = await HttpReply.Created(ValueTask.FromResult(item),
            static value => $"/api/v1/groups/{value.Id}").ConfigureAwait(true);

        Assert.Equal(201, created.StatusCode);
        Assert.Equal("/api/v1/groups/7", created.Location);
        Assert.Same(item, created.Value);
    }

    [Fact]
    public async Task EmptyResultsWaitForCompletionAndDiscardTheReturnValue()
    {
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var result = HttpReply.NoContent(new ValueTask<int>(completion.Task));
        Assert.False(result.IsCompleted);
        completion.SetResult(9);
        var typed = await result.ConfigureAwait(true);
        Assert.Equal(204, typed.StatusCode);

        var erased = await HttpReply.Empty(ValueTask.FromResult(9)).ConfigureAwait(true);
        Assert.Equal(204, Assert.IsAssignableFrom<IStatusCodeHttpResult>(erased).StatusCode);
        Assert.False(erased is IValueHttpResult);
    }

    [Fact]
    public async Task FailuresAreNotConvertedIntoSuccessResponses()
    {
        var error = new InvalidOperationException();
        var result = HttpReply.Empty(ValueTask.FromException<int>(error));
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() => result).ConfigureAwait(true);
        Assert.Same(error, actual);
    }

    [Fact]
    public async Task CanceledWorkRetainsTheOriginalCancellationToken()
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync().ConfigureAwait(true);

        var result = HttpReply.Ok(ValueTask.FromCanceled<Guid>(source.Token));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result).ConfigureAwait(true);
        Assert.Equal(source.Token, error.CancellationToken);
    }
}
