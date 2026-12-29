using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Services;

public sealed class IdentityService(
    UserManager<GhaylUser> userManager,
    IMultiTenantContextAccessor<AppTenantInfo>? multiTenantContextAccessor,
    ILogger<IdentityService> logger,
    IGroupRoleService groupRoleService,
    TimeProvider timeProvider,
    IdentityDbContext dbContext,
    IOptions<TenantGraceOptions> graceOptions) : IIdentityService
{
    private const string TenantColumn = "TenantId";
    private const string RefreshDenied = "Identity.RefreshTokenInvalidOrExpired";
    private static readonly Action<ILogger, Exception?> LogDenied =
        LoggerMessage.Define(LogLevel.Debug, new EventId(2, "SignInDenied"), "Sign-in rejected.");

    private readonly TimeSpan _grace = TimeSpan.FromDays(
        graceOptions?.Value.GracePeriodDays ?? throw new ArgumentNullException(nameof(graceOptions)));
    private readonly IServiceProvider? _scopedServices;

    // DI can supply the scope for a separately authorized impersonation lookup.
    // A caller using the original constructor can access only its current store.
    public IdentityService(
        UserManager<GhaylUser> userManager,
        IMultiTenantContextAccessor<AppTenantInfo>? multiTenantContextAccessor,
        ILogger<IdentityService> logger,
        IGroupRoleService groupRoleService,
        TimeProvider timeProvider,
        IdentityDbContext dbContext,
        IOptions<TenantGraceOptions> graceOptions,
        IServiceProvider scopedServices)
        : this(userManager, multiTenantContextAccessor, logger, groupRoleService, timeProvider, dbContext, graceOptions)
    {
        _scopedServices = scopedServices ?? throw new ArgumentNullException(nameof(scopedServices));
    }

    public async Task<(string Subject, IEnumerable<Claim> Claims)?> ValidateCredentialsAsync(
        string email,
        string password,
        string? twoFactorCode = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(password);
        ct.ThrowIfCancellationRequested();
        var tenant = RequireTenant();
        var user = await userManager.FindByEmailAsync(email.Trim().Normalize()).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (user is null)
        {
            throw InvalidCredentials();
        }

        await CheckPasswordAsync(user, password, ct).ConfigureAwait(false);
        ValidateAccount(user, tenant);
        await CheckAuthenticatorAsync(user, twoFactorCode, ct).ConfigureAwait(false);
        return await ProjectAsync(user, tenant.Id, ct).ConfigureAwait(false);
    }

    public async Task<(string Subject, IEnumerable<Claim> Claims)?> ValidateRefreshTokenAsync(
        string refreshToken,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var tenant = RequireTenant();
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            throw new UnauthorizedException(RefreshDenied).Localized<IdentityResources>("Identity.RefreshTokenInvalidOrExpired");
        }

        string digest = HashToken(refreshToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = await dbContext.Users.AsNoTracking().SingleOrDefaultAsync(
            item => EF.Property<string>(item, TenantColumn) == tenant.Id
                && item.RefreshToken == digest && item.RefreshTokenExpiryTime > now,
            ct).ConfigureAwait(false);
        if (user is null)
        {
            throw new UnauthorizedException(RefreshDenied).Localized<IdentityResources>("Identity.RefreshTokenInvalidOrExpired");
        }

        ValidateAccount(user, tenant);
        return await ProjectAsync(user, tenant.Id, ct).ConfigureAwait(false);
    }

    public async Task StoreRefreshTokenAsync(
        string subject,
        string refreshToken,
        DateTime expiresAtUtc,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        ct.ThrowIfCancellationRequested();
        string tenantId = RequireTenant().Id;
        string digest = HashToken(refreshToken);
        var utc = expiresAtUtc.Kind == DateTimeKind.Local
            ? expiresAtUtc.ToUniversalTime()
            : DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);

        // The caller binds an actor's home scope before restoring a session.
        // A plain subject must never select another tenant for this write.
        int updated = await dbContext.Users
            .Where(user => user.Id == subject && EF.Property<string>(user, TenantColumn) == tenantId)
            .ExecuteUpdateAsync(update => update
                .SetProperty(user => user.RefreshToken, digest)
                .SetProperty(user => user.RefreshTokenExpiryTime, utc), ct)
            .ConfigureAwait(false);
        if (updated == 0)
        {
            throw new UnauthorizedException("Identity.UserNotFound").Localized<IdentityResources>("Identity.UserNotFound");
        }
    }

    // Only the authorized impersonation and return handlers may select a target.
    // This path deliberately projects direct roles alone.
    public async Task<(string Subject, IEnumerable<Claim> Claims)?> BuildClaimsForUserAsync(
        string userId,
        string tenantId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(tenantId);
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(tenantId))
        {
            return null;
        }

        var current = RequireTenant();
        if (string.Equals(current.Id, tenantId, StringComparison.Ordinal))
        {
            return await TargetAsync(dbContext, current, userId, ct).ConfigureAwait(false);
        }

        if (_scopedServices is null)
        {
            return null;
        }

        return await BoundSession.InTenantAsync(
            _scopedServices,
            tenantId,
            services =>
            {
                var resolved = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
                    .MultiTenantContext.TenantInfo;
                if (resolved is null || !string.Equals(resolved.Id, tenantId, StringComparison.Ordinal))
                {
                    throw new UnauthorizedException();
                }

                return TargetAsync(services.GetRequiredService<IdentityDbContext>(), resolved, userId, ct);
            },
            ct).ConfigureAwait(false);
    }

    private async Task<(string Subject, IEnumerable<Claim> Claims)?> TargetAsync(
        IdentityDbContext context,
        AppTenantInfo tenant,
        string userId,
        CancellationToken ct)
    {
        var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(
            item => item.Id == userId && EF.Property<string>(item, TenantColumn) == tenant.Id,
            ct).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        ValidateAccount(user, tenant);
        var roles = await (
            from link in context.UserRoles
            join role in context.Roles on link.RoleId equals role.Id
            where link.UserId == user.Id && role.Name != null
            select role.Name)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return WithRoles(user, tenant.Id, roles);
    }

    private async Task CheckPasswordAsync(GhaylUser user, string password, CancellationToken ct)
    {
        bool lockout = userManager.SupportsUserLockout;
        if (lockout && await userManager.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            const string locked = "Identity.AccountLocked";
            throw new CustomException(locked, Array.Empty<string>(), HttpStatusCode.Locked)
                .Localized<IdentityResources>("Identity.AccountLocked");
        }

        ct.ThrowIfCancellationRequested();
        if (!await userManager.CheckPasswordAsync(user, password).ConfigureAwait(false))
        {
            if (lockout)
            {
                await userManager.AccessFailedAsync(user).ConfigureAwait(false);
            }

            throw InvalidCredentials();
        }

        if (lockout)
        {
            var reset = await userManager.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
            if (!reset.Succeeded)
            {
                throw InvalidCredentials();
            }
        }

        ct.ThrowIfCancellationRequested();
    }

    private async Task CheckAuthenticatorAsync(GhaylUser user, string? code, CancellationToken ct)
    {
        if (!user.TwoFactorEnabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            const string required = "Identity.TwoFactorRequired";
            throw new CustomException("two_factor_required: " + required, Array.Empty<string>(), HttpStatusCode.Unauthorized)
                .Localized<IdentityResources>("Identity.TwoFactorRequired");
        }

        ct.ThrowIfCancellationRequested();
        bool valid = await userManager.VerifyTwoFactorTokenAsync(
            user, userManager.Options.Tokens.AuthenticatorTokenProvider, code).ConfigureAwait(false);
        if (!valid)
        {
            const string invalid = "Identity.TwoFactorInvalid";
            throw new UnauthorizedException("two_factor_invalid: " + invalid).Localized<IdentityResources>("Identity.TwoFactorInvalid");
        }
    }

    private AppTenantInfo RequireTenant()
    {
        var current = multiTenantContextAccessor?.MultiTenantContext.TenantInfo;
        if (current is null || string.IsNullOrWhiteSpace(current.Id))
        {
            throw new UnauthorizedException();
        }

        return current;
    }

    private void ValidateAccount(GhaylUser user, AppTenantInfo tenant)
    {
        if (!user.IsActive)
        {
            throw new UnauthorizedException("Identity.UserDeactivated").Localized<IdentityResources>("Identity.UserDeactivated");
        }

        if (!user.EmailConfirmed)
        {
            throw new UnauthorizedException("Identity.EmailNotConfirmed").Localized<IdentityResources>("Identity.EmailNotConfirmed");
        }

        if (string.Equals(tenant.Id, MultitenancyConstants.Root.Id, StringComparison.Ordinal))
        {
            return;
        }

        if (!tenant.IsActive)
        {
            throw new UnauthorizedException("Identity.TenantDeactivated").Localized<IdentityResources>("Identity.TenantDeactivated", tenant.Id);
        }

        // Subtract before comparing so perpetual tenants can use DateTime.MaxValue.
        if (timeProvider.GetUtcNow().UtcDateTime - tenant.ValidUpto > _grace)
        {
            throw new UnauthorizedException("Identity.TenantValidityExpired").Localized<IdentityResources>("Identity.TenantValidityExpired", tenant.Id);
        }
    }

    private UnauthorizedException InvalidCredentials()
    {
        LogDenied(logger, null);
        return new UnauthorizedException();
    }

    internal static string HashToken(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private async Task<(string Subject, IEnumerable<Claim> Claims)> ProjectAsync(
        GhaylUser user,
        string tenantId,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var direct = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        var inherited = await groupRoleService.GetUserGroupRolesAsync(user.Id, ct).ConfigureAwait(false);
        return WithRoles(user, tenantId, direct.Concat(inherited));
    }

    private static (string Subject, IEnumerable<Claim> Claims) WithRoles(
        GhaylUser user,
        string tenantId,
        IEnumerable<string> roles)
    {
        var claims = CreateBasicClaims(user, tenantId);
        foreach (string role in roles.Distinct(StringComparer.Ordinal))
        {
            if (!string.IsNullOrWhiteSpace(role))
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }
        }

        return (user.Id, claims);
    }

    internal static List<Claim> CreateBasicClaims(GhaylUser user, string tenantId)
    {
        string email = user.Email ?? string.Empty;
        string first = user.FirstName ?? string.Empty;
        string last = user.LastName ?? string.Empty;
        string fullName = $"{first} {last}".Trim();
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, email),
            new(JwtRegisteredClaimNames.Name, fullName.Length == 0 ? email : fullName),
            new(ClaimTypes.NameIdentifier, user.Id),
            new(ClaimTypes.Email, email),
            new(ClaimTypes.Name, first),
            new(ClaimTypes.Surname, last),
            new(ClaimTypes.MobilePhone, user.PhoneNumber ?? string.Empty),
            new("fullName", fullName),
            new("tenant", tenantId),
            new("image_url", user.ImageUrl?.ToString() ?? string.Empty)
        ];

        if (!string.IsNullOrWhiteSpace(user.Locale))
        {
            claims.Add(new Claim("locale", user.Locale));
        }

        return claims;
    }
}
