using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Storage.Local;

internal sealed record LocalDownloadGrant(string Root, string Key, string? Tenant, string Disposition);

/// <summary>
/// Install before static file handling on local hosts. Exclude query strings from request logs.
/// A download grant is a bearer capability issued only after the caller's file access check.
/// </summary>
public static class LocalDownloadExtensions
{
    internal const string Route = "/_ghayl/download";

    public static IApplicationBuilder UseLocalDownloadProtection(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var environment = app.ApplicationServices.GetRequiredService<IWebHostEnvironment>();
        var paths = LocalObjectPaths.For(environment);
        return app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (request.Path.Equals(Route, StringComparison.OrdinalIgnoreCase))
            {
                await ServeAsync(context).ConfigureAwait(false);
                return;
            }

            if (IsRead(request) && !MayServe(paths, request.Path.Value))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            await next(context).ConfigureAwait(false);
        });
    }

    private static bool IsRead(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);

    private static bool MayServe(LocalObjectPaths paths, string? value)
    {
        if (string.IsNullOrEmpty(value) || value == "/")
        {
            return true;
        }

        var path = value.EndsWith('/', StringComparison.Ordinal) ? value[..^1] : value;
        if (!StoragePath.TryParse(path, out var key, out var origin) || origin is not null ||
            LocalObjectPaths.IsPrivate(key) || LocalObjectPaths.IsManagedFile(key) || key.Split('/', 2)[0].Contains('~', StringComparison.Ordinal))
        {
            return false;
        }

        // Reject aliases via links or junctions anywhere under the static root.
        return paths.IsSafe(Path.GetFullPath(key, paths.Root), allowDirectory: true);
    }

    private static async Task ServeAsync(HttpContext context)
    {
        var response = context.Response;
        response.Headers.CacheControl = "private, no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.XContentTypeOptions = "nosniff";
        var token = context.Request.Query["grant"].ToString();
        var grant = LocalStorageService.Downloads.Read(token, consume: false);
        if (grant is null || LocalObjectPaths.IsManagedFile(grant.Key) || !IsRead(context.Request))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var service = context.RequestServices.GetRequiredService<LocalStorageService>();
        var current = service.CurrentTenant;
        if (!string.Equals(service.Root, grant.Root, StringComparison.Ordinal) ||
            !StoragePath.AllowsTenant(grant.Key, current) ||
            (current is not null && grant.Tenant is { } owner && current != owner))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        var file = await service.DownloadAsync(grant.Key, context.RequestAborted).ConfigureAwait(false);
        if (file is null)
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        response.Headers.ContentDisposition = grant.Disposition;
        await Results.Stream(file.Stream, file.ContentType, enableRangeProcessing: true)
            .ExecuteAsync(context).ConfigureAwait(false);
    }
}
