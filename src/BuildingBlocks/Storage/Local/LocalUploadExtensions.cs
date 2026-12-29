using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Storage.Local;

/// <summary>Install after CORS and before static files. Suppress request query logging at the host and proxy.</summary>
public static class LocalUploadExtensions
{
    public static IApplicationBuilder UseLocalUploadProtection(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var endpoint = app.ApplicationServices.GetService<LocalUploadEndpoint>();
        var scopes = app.ApplicationServices.GetRequiredService<IServiceScopeFactory>();
        return app.Use((context, next) => context.Request.Path.StartsWithSegments(
            LocalUploadEndpoint.Route, StringComparison.OrdinalIgnoreCase)
                ? ServeAsync(context, endpoint, scopes)
                : next(context));
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "A failed capability request must never expose provider errors or reach static serving.")]
    private static async Task ServeAsync(HttpContext context, LocalUploadEndpoint? endpoint, IServiceScopeFactory scopes)
    {
        var request = context.Request;
        var response = context.Response;
        response.Headers.CacheControl = "private, no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.XContentTypeOptions = "nosniff";
        response.StatusCode = StatusCodes.Status404NotFound;
        response.ContentLength = 0;
        if (context.Features.Get<IStatusCodePagesFeature>() is { } pages)
        {
            pages.Enabled = false;
        }

        try
        {
            var query = ExtractQuery(request);
            if (query is null || endpoint?.Consume(query) is not { } grant)
            {
                return;
            }

            if (request.ContentLength > grant.Maximum)
            {
                response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }

            if (request.ContentLength == 0 ||
                !grant.ContentType.Equals(request.ContentType, StringComparison.OrdinalIgnoreCase) ||
                request.Headers.ContainsKey("Content-Encoding") || request.Headers.ContainsKey("Content-Range"))
            {
                response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
            var remaining = grant.ExpiresAt - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
            {
                return;
            }

            lifetime.CancelAfter(remaining);
            var created = await ReceiveAsync(scopes, grant, request, lifetime.Token).ConfigureAwait(false);
            response.StatusCode = created ? StatusCodes.Status204NoContent : StatusCodes.Status409Conflict;
        }
        catch (Exception error) when (error is OperationCanceledException or UnauthorizedAccessException)
        {
            response.StatusCode = StatusCodes.Status404NotFound;
        }
        catch (Exception error) when (error is InvalidDataException or BadHttpRequestException)
        {
            response.StatusCode = StatusCodes.Status400BadRequest;
        }
        catch (Exception)
        {
            response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    private static string? ExtractQuery(HttpRequest request)
    {
        var query = request.QueryString.Value;
        var feature = request.HttpContext.Features.Get<IHttpRequestFeature>();
        var raw = feature?.RawTarget;
        request.QueryString = QueryString.Empty;
        if (feature is not null)
        {
            feature.RawTarget = LocalUploadEndpoint.Route;
        }

        if (query is null || request.Method != HttpMethods.Put || request.PathBase.HasValue ||
            request.Path.Value != LocalUploadEndpoint.Route || raw != LocalUploadEndpoint.Route + query ||
            request.Headers.ContainsKey("Authorization") || request.Headers.ContainsKey("Proxy-Authorization") ||
            request.Headers.ContainsKey("Cookie") || request.Headers.ContainsKey(MultitenancyConstants.Identifier) ||
            request.HttpContext.User.Identities.Any(identity => identity.IsAuthenticated))
        {
            return null;
        }

        return query;
    }

    private static async Task<bool> ReceiveAsync(IServiceScopeFactory scopes, LocalUploadGrant grant,
        HttpRequest request, CancellationToken token)
    {
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var previous = accessor.MultiTenantContext;
        if ((previous.TenantInfo is { } ambient && ambient.Id != grant.Tenant) ||
            !ManagedUploadKeys.IsPending(grant.Key, grant.Tenant, grant.Maximum))
        {
            throw new UnauthorizedAccessException();
        }

        var tenant = await RequireTenantAsync(scopes, grant, token).ConfigureAwait(false);
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            var storage = services.GetRequiredService<LocalStorageService>();
            if (storage.Root != grant.Root || storage.ActiveTenant() != grant.Tenant ||
                storage.Paths.Resolve(grant.Key, grant.Tenant) is not { } target)
            {
                throw new UnauthorizedAccessException();
            }

            return await LocalConditionalWrite.PublishAsync(storage.Paths, target, request.Body, grant.Maximum,
                request.ContentLength, RecheckAsync, token).ConfigureAwait(false);

            async ValueTask<bool> RecheckAsync()
            {
                _ = await RequireTenantAsync(scopes, grant, token).ConfigureAwait(false);
                return storage.ActiveTenant() == grant.Tenant && grant.ExpiresAt > DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static Task<AppTenantInfo> RequireTenantAsync(IServiceScopeFactory scopes, LocalUploadGrant grant,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // Finbuckle's store API takes no token. The independent lookup owns its scope even if the request ends.
        return LookupAsync(scopes, grant).WaitAsync(token);
    }

    private static async Task<AppTenantInfo> LookupAsync(IServiceScopeFactory scopes, LocalUploadGrant grant)
    {
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        var authorities = services.GetServices<IMultiTenantStore<AppTenantInfo>>()
            .Where(store => store is not DistributedCacheStore<AppTenantInfo>).Take(2).ToArray();
        if (authorities.Length == 1)
        {
            var tenant = await authorities[0].GetAsync(grant.Tenant).ConfigureAwait(false);
            if (tenant is { IsActive: true } && tenant.Id == grant.Tenant &&
                services.GetRequiredService<TenantAccessWindow>().Allows(tenant, DateTime.UtcNow))
            {
                return tenant;
            }
        }

        throw new UnauthorizedAccessException();
    }
}
