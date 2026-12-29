using System.Threading.Channels;
using GhaylStack.Framework.Core.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.Sse;

public static class GhaylSseEndpoints
{
    public static IEndpointRouteBuilder MapGhaylSseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapPost("/api/v1/sse/token", IssueAsync)
            .WithName("SseToken")
            .WithSummary("Issue a short-lived SSE stream token")
            .WithTags("SSE")
            .RequireAuthorization();
        endpoints.MapGet("/api/v1/sse/stream", StreamAsync)
            .WithName("SseStream")
            .WithSummary("Server-Sent Events stream (authenticates via ?token= issued from /sse/token)")
            .WithTags("SSE")
            .ExcludeFromDescription()
            .AllowAnonymous();
        return endpoints;
    }

    private static async Task<IResult> IssueAsync(
        [FromServices] ICurrentUser user,
        [FromServices] ISseTokenService tickets,
        CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated())
        {
            return Results.Unauthorized();
        }

        Guid subject = user.GetUserId();
        string? tenant = user.GetTenant();
        if (subject == Guid.Empty || string.IsNullOrWhiteSpace(tenant))
        {
            return Results.Unauthorized();
        }

        Guid token = await tickets.IssueAsync(subject.ToString("D"), tenant, cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { token });
    }

    private static async Task StreamAsync(
        [FromQuery] Guid token,
        [FromServices] ISseTokenService tickets,
        [FromServices] SseConnectionManager streams,
        HttpContext context)
    {
        CancellationToken cancellation = context.RequestAborted;
        // The framework rejects missing or malformed query values before any ticket access.
        SsePrincipal? principal = await tickets.ConsumeAsync(token, cancellation).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(principal?.UserId) || string.IsNullOrWhiteSpace(principal.TenantId))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        HttpResponse response = context.Response;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers.Connection = "keep-alive";
        response.Headers["X-Accel-Buffering"] = "no";
        var (connectionId, reader) = streams.Connect(principal.UserId, principal.TenantId);
        try
        {
            await WriteAsync(response, ":connected\n\n", cancellation).ConfigureAwait(false);
            TimeProvider clock = context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            await PumpAsync(response, reader, clock, cancellation).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // The client closed its stream.
        }
        finally
        {
            streams.Disconnect(connectionId);
        }
    }

    private static async Task PumpAsync(
        HttpResponse response,
        ChannelReader<SseEvent> reader,
        TimeProvider clock,
        CancellationToken cancellation)
    {
        using PeriodicTimer timer = new(TimeSpan.FromSeconds(15), clock);
        // Keep exactly one waiter for each source. A burst of events must not reset the heartbeat clock.
        Task<bool> NextTick() => timer.WaitForNextTickAsync(cancellation).AsTask();
        Task<bool> NextMessage() => reader.WaitToReadAsync(cancellation).AsTask();
        Task<bool> tick = NextTick();
        Task<bool> available = NextMessage();
        while (!cancellation.IsCancellationRequested)
        {
            await Task.WhenAny(tick, available).ConfigureAwait(false);
            if (tick.IsCompleted && await tick.ConfigureAwait(false))
            {
                await WriteAsync(response, ":heartbeat\n\n", cancellation).ConfigureAwait(false);
                tick = NextTick();
            }

            if (available.IsCompleted)
            {
                if (!await available.ConfigureAwait(false))
                {
                    return;
                }

                while (!tick.IsCompleted && reader.TryRead(out SseEvent? message))
                {
                    await WriteAsync(response, Format(message), cancellation).ConfigureAwait(false);
                }

                available = NextMessage();
            }
        }
    }

    private static string Format(SseEvent message)
    {
        string id = message.Id is null ? string.Empty : $"id: {message.Id}\n";
        string lines = message.Data.ReplaceLineEndings("\n").Replace("\n", "\ndata: ", StringComparison.Ordinal);
        return $"{id}event: {message.EventType}\ndata: {lines}\n\n";
    }

    private static async Task WriteAsync(HttpResponse response, string frame, CancellationToken cancellation)
    {
        await response.WriteAsync(frame, cancellation).ConfigureAwait(false);
        await response.Body.FlushAsync(cancellation).ConfigureAwait(false);
    }
}
