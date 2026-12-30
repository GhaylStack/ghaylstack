using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Data;

internal sealed class IdentityDbInitializer(
    ILogger<IdentityDbInitializer> logger,
    IdentityDbContext context,
    RoleManager<GhaylRole> roleManager,
    UserManager<GhaylUser> userManager,
    TimeProvider timeProvider,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    ITenantInitialPasswordBuffer passwordBuffer,
    IConfiguration configuration) : IDbInitializer
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? tenantId = multiTenantContextAccessor.MultiTenantContext.TenantInfo?.Id;
        CheckScope(tenantId, cancellationToken);
        var database = context.Database;
        var pending = await database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (pending.Any())
        {
            CheckScope(tenantId, cancellationToken);
            await database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = multiTenantContextAccessor.MultiTenantContext.TenantInfo;
        if (tenant is null || string.IsNullOrWhiteSpace(tenant.Id))
        {
            return;
        }

        string tenantId = tenant.Id;
        string? administratorEmail = tenant.AdminEmail;
        string? administratorRoleId = null;
        foreach (string name in RoleConstants.DefaultRoles)
        {
            CheckScope(tenantId, cancellationToken);
            var role = await FindOrCreateRoleAsync(name, tenantId, cancellationToken).ConfigureAwait(false);
            if (name == RoleConstants.Admin)
            {
                administratorRoleId = role.Id;
            }

            var permissions = Permissions(name, tenantId);
            await SupplyClaimsAsync(role, permissions, tenantId, cancellationToken).ConfigureAwait(false);
        }

        CheckScope(tenantId, cancellationToken);
        await PrepareGroupsAsync(tenantId, administratorRoleId, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(administratorEmail))
        {
            await PrepareAdministratorAsync(tenantId, administratorEmail, cancellationToken).ConfigureAwait(false);
        }
    }

    private void CheckScope(string? tenantId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context.TenantInfo?.Id != tenantId || multiTenantContextAccessor.MultiTenantContext.TenantInfo?.Id != tenantId)
        {
            throw Failure("The identity store does not match the active tenant.",
                "مخزن الهوية لا يطابق المستأجر النشط.");
        }
    }

    private async Task<GhaylRole> FindOrCreateRoleAsync(string name, string tenantId, CancellationToken cancellationToken)
    {
        var role = await roleManager.FindByNameAsync(name).ConfigureAwait(false);
        if (role is not null)
        {
            return role;
        }

        CheckScope(tenantId, cancellationToken);
        role = new GhaylRole(name, $"{name} Role for {tenantId} Tenant");
        var result = await roleManager.CreateAsync(role).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            throw Failure("Identity rejected a required default role.", "تعذّر إنشاء دور افتراضي مطلوب.");
        }

        return role;
    }

    private static IEnumerable<GhaylPermission> Permissions(string role, string tenantId) => role switch
    {
        RoleConstants.Basic => PermissionConstants.Basic.Where(p => !p.IsRoot),
        RoleConstants.Admin when tenantId == MultitenancyConstants.Root.Id =>
            PermissionConstants.Admin.Concat(PermissionConstants.Root),
        RoleConstants.Admin => PermissionConstants.Admin.Where(p => !p.IsRoot),
        _ => []
    };

    private async Task SupplyClaimsAsync(GhaylRole role, IEnumerable<GhaylPermission> permissions,
        string tenantId, CancellationToken cancellationToken)
    {
        CheckScope(tenantId, cancellationToken);
        var required = permissions.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        if (required.Count == 0)
        {
            return;
        }

        var missing = await MissingAsync().ConfigureAwait(false);
        bool recovering = false;
        while (missing.Count != 0)
        {
            CheckScope(tenantId, cancellationToken);
            var now = timeProvider.GetUtcNow();
            var batch = missing.Select(name => new GhaylRoleClaim
            {
                RoleId = role.Id,
                ClaimType = ClaimConstants.Permission,
                ClaimValue = name,
                CreatedBy = "application",
                CreatedOn = now
            }).ToArray();

            context.RoleClaims.AddRange(batch);
            try
            {
                await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DbUpdateException error) when (
                RoleClaimUniqueness.IsDuplicateRoleClaim(error) &&
                error.Entries.All(entry => entry.Entity is GhaylRoleClaim candidate && batch.Contains(candidate)))
            {
                // PostgreSQL rolls back the whole batch. Retire only our inserts and read the winner's grants.
                foreach (var claim in batch)
                {
                    context.Entry(claim).State = EntityState.Detached;
                }

                logger.LogRoleClaimsAlreadyInserted(role.Name, tenantId);
                var remaining = await MissingAsync().ConfigureAwait(false);
                if (remaining.Count >= missing.Count)
                {
                    // Every retry must make progress, even when other writers keep colliding.
                    throw;
                }

                missing = remaining;
                recovering = true;
                continue;
            }

            if (recovering && (await MissingAsync().ConfigureAwait(false)).Count != 0)
            {
                throw Failure("Required permissions are still missing after a concurrent update.",
                    "لا تزال بعض الصلاحيات المطلوبة مفقودة بعد تحديث متزامن.");
            }

            return;
        }

        async Task<HashSet<string>> MissingAsync()
        {
            CheckScope(tenantId, cancellationToken);
            var stored = await context.RoleClaims.AsNoTracking()
                .Where(c => c.RoleId == role.Id && c.ClaimType == ClaimConstants.Permission)
                .Select(c => c.ClaimValue)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            var difference = new HashSet<string>(required, StringComparer.Ordinal);
            difference.ExceptWith(stored.OfType<string>());
            return difference;
        }
    }

    private async Task PrepareGroupsAsync(string tenantId, string? administratorRoleId, CancellationToken cancellationToken)
    {
        const string Everyone = "All Users";
        const string Administrators = "Administrators";
        var groups = await context.Groups
            .Where(g => g.IsSystemGroup && !g.IsDeleted && (g.Name == Everyone || g.Name == Administrators))
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        CheckScope(tenantId, cancellationToken);
        bool changed = false;
        EnsureGroup(Everyone, isDefault: true);
        var administrators = EnsureGroup(Administrators, isDefault: false);
        if (administratorRoleId is not null &&
            !await context.GroupRoles.AnyAsync(
                link => link.GroupId == administrators.Id && link.RoleId == administratorRoleId,
                cancellationToken).ConfigureAwait(false))
        {
            context.GroupRoles.Add(GroupRole.Create(administrators.Id, administratorRoleId));
            changed = true;
        }

        if (changed)
        {
            CheckScope(tenantId, cancellationToken);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        Group EnsureGroup(string name, bool isDefault)
        {
            var group = groups.SingleOrDefault(g => g.Name == name);
            if (group is null)
            {
                group = Group.Create(name, isDefault: isDefault, isSystemGroup: true, createdBy: "System");
                context.Groups.Add(group);
                changed = true;
            }
            else if (group.IsDefault != isDefault)
            {
                group.SetAsDefault(isDefault, "System");
                changed = true;
            }

            return group;
        }
    }

    private async Task PrepareAdministratorAsync(string tenantId, string email, CancellationToken cancellationToken)
    {
        CheckScope(tenantId, cancellationToken);
        var account = await userManager.FindByEmailAsync(email).ConfigureAwait(false);
        CheckScope(tenantId, cancellationToken);
        if (account is null)
        {
            string? password = passwordBuffer.TryConsume(tenantId);
            if (string.IsNullOrWhiteSpace(password))
            {
                password = configuration["Seed:DefaultAdminPassword"];
            }

            if (string.IsNullOrWhiteSpace(password))
            {
                throw Failure("The new administrator requires an initial password.",
                    "يلزم توفير كلمة مرور أولية للمسؤول الجديد.");
            }

            string firstName = tenantId.Trim().ToUpperInvariant();
            string username = $"{firstName}.{RoleConstants.Admin.ToUpperInvariant()}";
            account = new GhaylUser
            {
                UserName = username,
                NormalizedUserName = username,
                FirstName = firstName,
                LastName = RoleConstants.Admin,
                Email = email,
                EmailConfirmed = true,
                PhoneNumberConfirmed = true,
                IsActive = true,
                ImageUrl = null
            };
            var created = await userManager.CreateAsync(account, password).ConfigureAwait(false);
            if (!created.Succeeded)
            {
                throw Failure("Identity rejected the initial administrator account.",
                    "تعذّر إنشاء حساب المسؤول الأول.");
            }
        }

        // A previous run may have stopped between creating the account and assigning its role.
        CheckScope(tenantId, cancellationToken);
        if (!await userManager.IsInRoleAsync(account, RoleConstants.Admin).ConfigureAwait(false))
        {
            CheckScope(tenantId, cancellationToken);
            var assigned = await userManager.AddToRoleAsync(account, RoleConstants.Admin).ConfigureAwait(false);
            if (!assigned.Succeeded)
            {
                throw Failure("Identity could not assign the administrator role.",
                    "تعذّر إسناد دور المسؤول إلى الحساب.");
            }
        }
    }

    private static InvalidOperationException Failure(string english, string arabic) =>
        new(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar" ? arabic : english);
}
