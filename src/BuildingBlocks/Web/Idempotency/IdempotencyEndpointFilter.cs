using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Idempotency;

/// <summary>Replays completed requests and coordinates ownership of keyed operations.</summary>
public sealed partial class IdempotencyEndpointFilter : IEndpointFilter
{
    private const string ReplayHeader = "Idempotency-Replayed";
    private const string InProgress = "Idempotency.RequestInProgress";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        var services = http.RequestServices;
        var options = services?.GetService<IOptions<IdempotencyOptions>>()?.Value
            ?? new IdempotencyOptions();
        var supplied = http.Request.Headers[options.HeaderName];
        var key = supplied.ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return await next(context);
        }

        if (supplied.Count != 1 || key.Length > options.MaxKeyLength)
        {
            return Results.Problem(
                title: "Invalid Idempotency-Key",
                instance: http.Request.Path.Value,
                statusCode: StatusCodes.Status400BadRequest);
        }

        http.RequestAborted.ThrowIfCancellationRequested();
        if (services is null)
        {
            return Retry(http);
        }

        var (tenant, caller, authenticated) = IdempotencyBindings.Resolve(http);
        if (authenticated && string.IsNullOrWhiteSpace(caller))
        {
            return Retry(http);
        }

        var logger = services.GetService<ILogger<IdempotencyEndpointFilter>>()
            ?? NullLogger<IdempotencyEndpointFilter>.Instance;
        var cache = ResolveCache(services, logger);
        if (cache is null)
        {
            http.RequestAborted.ThrowIfCancellationRequested();
            return Retry(http);
        }

        var entry = CacheEntry(http, tenant, caller, key);
        var first = await ReadAsync(cache, entry, logger, http.RequestAborted);
        if (first.Hit is { } ready)
        {
            return await ReplayAsync(http, ready);
        }

        http.RequestAborted.ThrowIfCancellationRequested();
        var (lease, busy) = await AcquireAsync(services, entry, options.ReservationTtl, logger);
        try
        {
            // A competing owner may have committed between our first read and the lock attempt.
            var second = await ReadAsync(cache, entry, logger, http.RequestAborted);
            http.RequestAborted.ThrowIfCancellationRequested();
            if (second.Hit is { } settled)
            {
                return await ReplayAsync(http, settled);
            }

            if (busy)
            {
                return Retry(http, busy: true);
            }

            if (!second.Available || lease is null || !lease.Live)
            {
                return Retry(http);
            }

            var ttl = http.GetEndpoint()?.Metadata.GetMetadata<IdempotentEndpointMetadata>()?.Ttl
                ?? options.DefaultTtl;
            return await DispatchAsync(context, next, cache, entry, lease, ttl, logger);
        }
        finally
        {
            if (lease is not null)
            {
                await lease.ReleaseAsync(logger);
            }
        }
    }

    private static IResult Retry(HttpContext http, bool busy = false)
    {
        http.Response.Headers.Remove(ReplayHeader);
        http.Response.Headers.RetryAfter = "1";
        if (!busy)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                instance: http.Request.Path.Value);
        }

        var messages = IdempotencyBindings.Messages(http.RequestServices);
        return Results.Problem(
            title: messages?["Error.Conflict"].Value ?? "Conflict",
            detail: messages?[InProgress].Value ?? "A request with this key is in progress.",
            statusCode: StatusCodes.Status409Conflict,
            instance: http.Request.Path.Value,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = InProgress });
    }

    private static string CacheEntry(HttpContext http, string? tenant, string? caller, string key)
    {
        const string common = "global";
        const string anonymous = "anon";

        var request = http.Request;
        var pattern = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var route = pattern ?? request.Path.Value ?? string.Empty;

        tenant = string.IsNullOrWhiteSpace(tenant) ? null : tenant;
        caller = string.IsNullOrWhiteSpace(caller) ? null : caller;
        var values = request.RouteValues
            .Where(static item => item.Value is not null)
            .OrderBy(static item => item.Key, StringComparer.Ordinal)
            .Select(static item => new KeyValuePair<string, string>(
                item.Key, Convert.ToString(item.Value, CultureInfo.InvariantCulture) ?? string.Empty))
            .ToArray();

        bool encodeScope = tenant?.Contains(':') == true;
        bool alternate = encodeScope || tenant == common || caller == anonymous ||
            caller?.Contains(':') == true || request.Method.Contains(':') || key.Contains(':') ||
            (pattern is null && route.Contains(':')) || route.Contains('[') || route.Contains(']') ||
            values.Any(static item => Delimited(item.Key) || Delimited(item.Value));

        if (alternate)
        {
            // The order and casing of these JSON members are part of the shared cache format.
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { tenant, caller, request.Method, route, values, key });
            var suffix = "~v2~" + Convert.ToHexStringLower(SHA256.HashData(bytes));
            var scope = encodeScope ? Convert.ToHexStringLower(Encoding.UTF8.GetBytes(tenant!)) : tenant ?? common;
            return IdempotencyBindings.Entry(scope, suffix);
        }

        if (values.Length != 0)
        {
            var pairs = values.Select(static item => $"{item.Key}={item.Value}");
            route = $"{route}[{string.Join("&", pairs)}]";
        }

        return IdempotencyBindings.Entry(tenant ?? common, $"{caller ?? anonymous}:{request.Method}:{route}:{key}");

        static bool Delimited(string text) => text.AsSpan().IndexOfAny("&=[]:") >= 0;
    }

    private static IDistributedCache? ResolveCache(IServiceProvider services, ILogger logger)
    {
        try
        {
            if (services.GetService<IDistributedCache>() is { } cache)
            {
                return cache;
            }
        }
        catch (Exception error) when (Recoverable(error))
        {
            // Provider messages may include connection details or application keys.
        }

        CacheUnavailable(logger);
        return null;
    }

    private static async ValueTask<(bool Available, CachedIdempotentResponse? Hit)> ReadAsync(
        IDistributedCache cache, string entry, ILogger logger, CancellationToken client)
    {
        client.ThrowIfCancellationRequested();
        byte[]? payload;
        try
        {
            payload = await cache.GetAsync(entry, client);
        }
        catch (Exception error) when (Recoverable(error))
        {
            client.ThrowIfCancellationRequested();
            CacheUnavailable(logger);
            return (false, null);
        }

        client.ThrowIfCancellationRequested();
        if (payload is not null)
        {
            try
            {
                var saved = JsonSerializer.Deserialize<CachedIdempotentResponse>(payload, JsonSerializerOptions.Web);
                if (saved is { StatusCode: >= 200 and < 300, Body: not null, Headers: not null }
                    && (saved.ContentType is null || !saved.ContentType.Any(char.IsControl)))
                {
                    return (true, saved);
                }
            }
            catch (JsonException)
            {
                // An invalid entry can be replaced after a confirmed reservation.
            }
        }

        return (true, null);
    }

    private static bool Allowed(string name, string? value) =>
        (name.Equals("Location", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ETag", StringComparison.OrdinalIgnoreCase))
        && !string.IsNullOrEmpty(value) && !value.Any(char.IsControl);

    private static async ValueTask<IResult> ReplayAsync(HttpContext http, CachedIdempotentResponse saved)
    {
        var client = http.RequestAborted;
        client.ThrowIfCancellationRequested();
        var response = http.Response;
        response.StatusCode = saved.StatusCode;
        response.ContentType = saved.ContentType;
        foreach (var (name, value) in saved.Headers)
        {
            if (Allowed(name, value))
            {
                response.Headers[name] = value;
            }
        }

        response.Headers[ReplayHeader] = "true";
        await response.Body.WriteAsync(saved.Body.AsMemory(), client);
        return Results.Empty;
    }

    private static async ValueTask<(Reservation? Lease, bool Busy)> AcquireAsync(
        IServiceProvider services, string entry, TimeSpan ttl, ILogger logger)
    {
        try
        {
            var name = IdempotencyBindings.Prefix(services) + "lock:" + entry;
            var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
            var connection = services.GetService<IConnectionMultiplexer>();
            if (connection is not null)
            {
                if (connection.GetDatabase() is { } database)
                {
                    var owner = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
                    var window = new Window(clock, ttl);
                    if (await database.LockTakeAsync(name, owner, ttl))
                    {
                        return (new Reservation(name, window, database, owner), false);
                    }

                    return (null, true);
                }
            }
            else if (!IdempotencyBindings.ExpectsRedis(services))
            {
                var window = new Window(clock, ttl);
                if (Local.TryClaim(name, window))
                {
                    return (new Reservation(name, window), false);
                }

                return (null, true);
            }
        }
        catch (Exception error) when (Recoverable(error))
        {
            // A failed remote attempt must never fall back to a process-local claim.
        }

        CoordinationFailed(logger);
        return (null, false);
    }

    // Reference equality identifies a particular local owner, including under a frozen clock.
    private sealed class Window(TimeProvider clock, TimeSpan lifetime)
    {
        private readonly long _start = clock.GetTimestamp();

        public bool Live => clock.GetElapsedTime(_start) < lifetime;

        public Window Restart(TimeSpan ttl) => new(clock, ttl);
    }

    private static class Local
    {
        private static readonly ConcurrentDictionary<string, Window> Claims = new(StringComparer.Ordinal);
        private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
        private static readonly Timer Collector = StartCollector();
        private static int _attempts;

        public static bool TryClaim(string name, Window candidate)
        {
            if ((Interlocked.Increment(ref _attempts) & 31) == 0)
            {
                Sweep();
            }

            while (!Claims.TryAdd(name, candidate))
            {
                if (!Claims.TryGetValue(name, out var previous))
                {
                    continue;
                }

                if (previous.Live)
                {
                    return false;
                }

                if (Claims.TryUpdate(name, candidate, previous))
                {
                    return true;
                }
            }

            return true;
        }

        public static bool Extend(string name, Window held, TimeSpan ttl) =>
            Claims.TryUpdate(name, held.Restart(ttl), held);

        public static void Remove(string name, Window held) =>
            Claims.TryRemove(new KeyValuePair<string, Window>(name, held));

        private static Timer StartCollector()
        {
            // Do not make the first request's execution context a process-lifetime root.
            if (ExecutionContext.IsFlowSuppressed())
            {
                return Create();
            }

            using var suppression = ExecutionContext.SuppressFlow();
            return Create();

            static Timer Create() => new(static _ => Collect(), null, Interval, Timeout.InfiniteTimeSpan);
        }

        private static void Collect()
        {
            Sweep();
            Collector.Change(Interval, Timeout.InfiniteTimeSpan);
        }

        private static void Sweep()
        {
            foreach (var pair in Claims)
            {
                try
                {
                    if (!pair.Value.Live)
                    {
                        Claims.TryRemove(pair);
                    }
                }
                catch (Exception error) when (Recoverable(error))
                {
                    // An unavailable clock cannot establish expiry. Leave this lease intact.
                }
            }
        }
    }

    private sealed class Reservation(string name, Window window, IDatabase? database = null, string owner = "")
    {
        private bool _retained;

        public bool Live => window.Live;

        public async ValueTask RetainAsync(TimeSpan ttl, ILogger logger)
        {
            // Even an ambiguous extension result must suppress unlock after a successful mutation.
            _retained = true;
            try
            {
                bool extended = database is null
                    ? Local.Extend(name, window, ttl)
                    : await database.LockExtendAsync(name, owner, ttl);
                if (extended)
                {
                    return;
                }
            }
            catch (Exception error) when (Recoverable(error))
            {
                // Leave the original reservation to expire if the provider could not extend it.
            }

            RetentionUnconfirmed(logger);
        }

        public async ValueTask ReleaseAsync(ILogger logger)
        {
            if (_retained)
            {
                return;
            }

            try
            {
                if (database is null)
                {
                    Local.Remove(name, window);
                }
                else if (!await database.LockReleaseAsync(name, owner))
                {
                    ReleaseFailed(logger);
                }
            }
            catch (Exception error) when (Recoverable(error))
            {
                ReleaseFailed(logger);
            }
        }
    }

    private static async ValueTask<object?> DispatchAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next,
        IDistributedCache cache,
        string entry,
        Reservation lease,
        TimeSpan ttl,
        ILogger logger)
    {
        var http = context.HttpContext;
        var response = http.Response;
        var client = http.RequestAborted;
        var destination = response.Body;
        long? initialPosition = destination.CanSeek ? destination.Position : null;
        var arguments = context.Arguments;
        List<(int Index, object Original)>? replaced = null;
        using var buffer = new MemoryStream();

        try
        {
            // The committed operation and persistence must survive a disconnected client.
            http.RequestAborted = CancellationToken.None;
            if (client.CanBeCanceled)
            {
                for (int i = 0; i < arguments.Count; i++)
                {
                    var original = arguments[i];
                    if (original is CancellationToken token && token == client)
                    {
                        (replaced ??= []).Add((i, original));
                        arguments[i] = CancellationToken.None;
                    }
                }
            }

            if (!lease.Live)
            {
                client.ThrowIfCancellationRequested();
                return Retry(http);
            }

            client.ThrowIfCancellationRequested();
            var value = await next(context);
            if (response.HasStarted || !ReferenceEquals(response.Body, destination) ||
                (initialPosition is long start && destination.Position != start))
            {
                return value ?? Results.Empty;
            }

            response.Body = buffer;
            await RenderAsync(http, value);
            if (!response.HasStarted && response.StatusCode is >= 200 and < 300 && lease.Live)
            {
                await StoreAsync(cache, entry, response, buffer, lease, ttl, logger);
            }
        }
        finally
        {
            if (!ReferenceEquals(response.Body, destination))
            {
                response.Body = destination;
            }

            http.RequestAborted = client;
            if (replaced is not null)
            {
                foreach (var (index, original) in replaced)
                {
                    arguments[index] = original;
                }
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(destination, client);
        return Results.Empty;
    }

    private static async ValueTask RenderAsync(HttpContext http, object? value)
    {
        var response = http.Response;
        switch (value)
        {
            case null:
                return;
            case IResult result:
                await result.ExecuteAsync(http);
                break;
            case string text:
                response.ContentType ??= "text/plain; charset=utf-8";
                await response.WriteAsync(text, CancellationToken.None);
                break;
            default:
                await response.WriteAsJsonAsync(value, value.GetType(), cancellationToken: CancellationToken.None);
                break;
        }

        await response.BodyWriter.FlushAsync(CancellationToken.None);
    }

    private static async ValueTask StoreAsync(
        IDistributedCache cache,
        string entry,
        HttpResponse response,
        MemoryStream buffer,
        Reservation lease,
        TimeSpan ttl,
        ILogger logger)
    {
        try
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, values) in response.Headers)
            {
                var value = values.ToString();
                if (Allowed(name, value))
                {
                    headers[name] = value;
                }
            }

            var payload = JsonSerializer.SerializeToUtf8Bytes(new CachedIdempotentResponse
            {
                StatusCode = response.StatusCode,
                ContentType = response.ContentType,
                Headers = headers,
                Body = buffer.ToArray()
            }, JsonSerializerOptions.Web);
            var expiry = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl };

            // Serializing a large response can consume the remainder of a short lease.
            if (lease.Live)
            {
                await cache.SetAsync(entry, payload, expiry, CancellationToken.None);
            }
        }
        catch (Exception error) when (Recoverable(error))
        {
            StorageFailed(logger);
            await lease.RetainAsync(ttl, logger);
        }
    }

    private static bool Recoverable(Exception error) =>
        error is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Idempotency coordination failed.")]
    private static partial void CoordinationFailed(ILogger logger);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Idempotency release failed.")]
    private static partial void ReleaseFailed(ILogger logger);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Idempotency cache read unavailable.")]
    private static partial void CacheUnavailable(ILogger logger);

    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "Idempotency response storage failed.")]
    private static partial void StorageFailed(ILogger logger);

    [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "Idempotency retention could not be confirmed.")]
    private static partial void RetentionUnconfirmed(ILogger logger);
}
