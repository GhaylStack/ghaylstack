using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace GhaylStack.Framework.Web.Operations;

/// <summary>Project one dispatch into the transport shape that ASP.NET uses for endpoint inference.</summary>
public static class HttpReply
{
    public static async Task<Ok<T>> Ok<T>(ValueTask<T> pending) =>
        TypedResults.Ok(await pending.ConfigureAwait(false));

    public static async Task<IResult> Value<T>(ValueTask<T> pending) =>
        Results.Ok(await pending.ConfigureAwait(false));

    public static async Task<Created<T>> Created<T>(ValueTask<T> pending, Func<T, string> location)
    {
        ArgumentNullException.ThrowIfNull(location);
        var resource = await pending.ConfigureAwait(false);
        return TypedResults.Created(new Uri(location(resource), UriKind.Relative), resource);
    }

    public static async Task<NoContent> NoContent<T>(ValueTask<T> pending)
    {
        await pending.ConfigureAwait(false);
        return TypedResults.NoContent();
    }

    public static async Task<IResult> Empty<T>(ValueTask<T> pending)
    {
        await pending.ConfigureAwait(false);
        return Results.NoContent();
    }
}
