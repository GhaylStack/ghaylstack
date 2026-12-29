using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal sealed class ManagedFileDeliveryMiddleware(
    RequestDelegate next,
    IServiceScopeFactory scopes,
    IOptions<ManagedFileDeliveryOptions> options,
    TimeProvider clock,
    ILogger<ManagedFileDeliveryMiddleware> logger)
{
    private static readonly Action<ILogger, string, Exception?> DependencyFailure = LoggerMessage.Define<string>(
        LogLevel.Warning, new EventId(1830, nameof(DependencyFailure)),
        "Managed file delivery stopped because a dependency raised {FailureType}.");

    private readonly string _prefix = ManagedFilePath.NormalizePrefix(options.Value.PathPrefix);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "Never fall through to static serving or expose provider exceptions for a managed path.")]
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!ManagedFilePath.Match(request, _prefix, out var path))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        ManagedFileResponse.Protect(context);
        if (path is null || !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) ||
            !ConsistentIdentity(context, path.TenantId))
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        try
        {
            await ServeAsync(context, path).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            context.RequestAborted.ThrowIfCancellationRequested();
            DependencyFailure(logger, error.GetType().Name, null);
            if (context.Response.HasStarted)
            {
                context.Abort();
                return;
            }

            ManagedFileResponse.Reject(context.Response, StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool ConsistentIdentity(HttpContext context, string tenantId)
    {
        var headers = context.Request.Headers;
        if (headers.TryGetValue(MultitenancyConstants.Identifier, out var supplied) &&
            (supplied.Count != 1 || supplied[0] != tenantId))
        {
            return false;
        }

        var authenticated = context.User.Identities.Any(identity => identity.IsAuthenticated);
        if (!authenticated && headers.ContainsKey("Authorization"))
        {
            return false;
        }

        var claims = context.User.FindAll(ClaimConstants.Tenant).ToArray();
        return (!authenticated || claims.Length != 0) && claims.All(claim => claim.Value == tenantId);
    }

    private async Task ServeAsync(HttpContext context, ManagedFilePath path)
    {
        using var admission = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        admission.CancelAfter(TimeSpan.FromSeconds(15));
        var token = admission.Token;
        token.ThrowIfCancellationRequested();

        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var previous = accessor.MultiTenantContext;
        if (previous.TenantInfo is { } ambient && ambient.Id != path.TenantId)
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        // The store's lookup API takes no token. Its own scope survives a canceled wait and
        // is disposed by the lookup itself, independently of the file admission scope.
        var tenant = await FindTenantAsync(path.TenantId).WaitAsync(token).ConfigureAwait(false);
        if (tenant is not { IsActive: true } || tenant.Id != path.TenantId ||
            tenant.ValidUpto < clock.GetUtcNow().UtcDateTime)
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            // Resolve the Files context and the storage service only after selecting the tenant.
            var reader = services.GetRequiredService<ManagedFileReader>();
            var file = await reader.OpenAsync(path, token).ConfigureAwait(false);
            if (file is null)
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            await using var body = file.Stream.ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            admission.CancelAfter(Timeout.InfiniteTimeSpan);
            // Changes after admission cannot revoke bytes already in flight. No database lock
            // is held while a slow HTTP client consumes the admitted stream.
            await ManagedFileResponse.SendAsync(context, file, context.RequestAborted).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private async Task<AppTenantInfo?> FindTenantAsync(string id)
    {
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var store = scope.ServiceProvider.GetServices<IMultiTenantStore<AppTenantInfo>>().Single();
        return await store.GetAsync(id).ConfigureAwait(false);
    }
}
