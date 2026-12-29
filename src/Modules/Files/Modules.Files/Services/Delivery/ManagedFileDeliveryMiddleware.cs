using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Contracts;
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
    TenantAccessWindow access,
    FileGrantCodec codec,
    PublicBrandImages brands,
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
        var protectedRoute = FileGrantCodec.IsRoute(request);
        ManagedFilePath? path = null;
        string? brandKey = null;
        if (!protectedRoute && !ManagedFilePath.Match(request, _prefix, out path, out brandKey))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        ManagedFileResponse.Protect(context);
        try
        {
            var grant = protectedRoute ? codec.Redeem(request) : null;
            if (protectedRoute)
            {
                path = ManagedFilePath.ForGrant(grant?.Key);
            }

            if (!(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)))
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            if (brandKey is not null)
            {
                await brands.ServeAsync(context, scopes, brandKey).ConfigureAwait(false);
                return;
            }

            if (path is null || !ConsistentIdentity(context, path.TenantId, grant?.Subject))
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            await ServeAsync(context, path, grant).ConfigureAwait(false);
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

    private static bool ConsistentIdentity(HttpContext context, string tenantId, FileGrantSubject? subject)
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

        if (subject is not null)
        {
            return subject.TenantId == tenantId &&
                ((!authenticated && !context.User.Claims.Any()) || FileGrantClaims.Matches(context.User, subject));
        }

        var claims = context.User.FindAll(ClaimConstants.Tenant).ToArray();
        return (!authenticated || claims.Length != 0) && claims.All(claim => claim.Value == tenantId);
    }

    private async Task ServeAsync(HttpContext context, ManagedFilePath path, FileGrant? grant)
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
            !access.Allows(tenant, clock.GetUtcNow().UtcDateTime))
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previousPrincipal = context.User;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            if (grant is not null && !await BindIdentityAsync(context, services, grant.Subject, token).ConfigureAwait(false))
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            // Resolve the Files context and the storage service only after selecting the tenant.
            var reader = services.GetRequiredService<ManagedFileReader>();
            var file = await reader.OpenAsync(path, grant, token).ConfigureAwait(false);
            if (file is null)
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            await using var body = file.Response.Stream.ConfigureAwait(false);
            if (grant is not null && grant.Subject.ExpiresAt <= clock.GetUtcNow())
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            token.ThrowIfCancellationRequested();
            admission.CancelAfter(Timeout.InfiniteTimeSpan);
            // Changes after admission cannot revoke bytes already in flight. No database lock
            // is held while a slow HTTP client consumes the admitted stream.
            await ManagedFileResponse.SendAsync(context, file, context.RequestAborted).ConfigureAwait(false);
        }
        finally
        {
            context.User = previousPrincipal;
            setter.MultiTenantContext = previous;
        }
    }

    private static async Task<bool> BindIdentityAsync(HttpContext context, IServiceProvider services,
        FileGrantSubject subject, CancellationToken token)
    {
        var validator = services.GetServices<IFileGrantIdentity>().SingleOrDefault();
        if (validator is null)
        {
            return false;
        }

        var principal = await validator.ValidateAsync(subject, token).ConfigureAwait(false);
        if (principal is null || !FileGrantClaims.Matches(principal, subject))
        {
            return false;
        }

        context.User = principal;
        services.GetRequiredService<ICurrentUserInitializer>().SetCurrentUser(principal);
        var current = services.GetRequiredService<ICurrentUser>();
        return current.IsAuthenticated() && current.GetUserId().ToString("D") == subject.SubjectId;
    }

    private async Task<AppTenantInfo?> FindTenantAsync(string id)
    {
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var store = ManagedTenantCatalog.Resolve(scope.ServiceProvider);
        return await store.GetAsync(id).ConfigureAwait(false);
    }
}
