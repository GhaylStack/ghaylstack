using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Events;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserRegistrationService(
    UserManager<GhaylUser> userManager,
    IdentityDbContext db,
    IJobService jobService,
    IMailService mailService,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    IOutboxStore outboxStore,
    IStringLocalizer<IdentityResources> localizer) : IUserRegistrationService
{
    public async Task<string> RegisterAsync(
        string firstName, string lastName, string email, string userName, string password, string confirmPassword,
        string phoneNumber, string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        if (password is null || !string.Equals(password, confirmPassword, StringComparison.Ordinal))
        {
            throw AccountScope.PasswordsDoNotMatch();
        }

        if (string.IsNullOrWhiteSpace(email))
        {
            throw AccountScope.UnableToRegisterUser();
        }

        var frontend = AccountLinks.Origin(origin);
        var user = new GhaylUser
        {
            FirstName = firstName,
            LastName = lastName,
            Email = email,
            UserName = userName,
            PhoneNumber = phoneNumber,
            IsActive = true,
            EmailConfirmed = false,
            PhoneNumberConfirmed = false,
        };
        await AccountWrites.ExecuteAsync(db, token => CreateAsync(user, tenant, password, token), cancellationToken)
            .ConfigureAwait(false);
        await QueueConfirmationAsync(user, tenant, frontend, cancellationToken).ConfigureAwait(false);
        return user.Id;
    }

    public async Task<string> GetOrCreateFromPrincipalAsync(
        ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);

        // The external authentication handler validates the issuer. Keep all claims on that one identity.
        if (principal.Identity is not ClaimsIdentity { IsAuthenticated: true } identity ||
            identity.FindAll("email_verified").Any(claim => !bool.TryParse(claim.Value, out bool ok) || !ok))
        {
            throw new UnauthorizedException().Localized<IdentityResources>("Identity.FailedToCreateUserFromPrincipal");
        }

        if (identity.FindAll(MultitenancyConstants.Identifier).Any(claim => claim.Value != tenant))
        {
            throw new UnauthorizedException().Localized<SharedResources>("Error.InvalidTenant");
        }

        string email = Read(ClaimTypes.Email, "email");
        if (string.IsNullOrWhiteSpace(email))
        {
            throw AccountScope.EmailClaimRequired();
        }

        var users = AccountScope.Users(userManager, tenant);
        string? normalized = userManager.NormalizeEmail(email);
        var existing = await users.Where(user => user.NormalizedEmail == normalized)
            .Select(user => user.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        string name = Read(ClaimTypes.Name, "preferred_username");
        if (string.IsNullOrWhiteSpace(name))
        {
            int separator = email.IndexOf('@', StringComparison.Ordinal);
            name = separator < 0 ? email : email[..separator];
        }

        string? login = userManager.NormalizeName(name);
        if (await users.AnyAsync(user => user.NormalizedUserName == login, cancellationToken).ConfigureAwait(false))
        {
            int keep = Math.Min(name.Length, 11);
            name = string.Concat(name.AsSpan(0, keep), "_", Guid.NewGuid().ToString("N").AsSpan(0, 19 - keep));
        }

        var account = new GhaylUser
        {
            UserName = name,
            FirstName = Read(ClaimTypes.GivenName, "given_name"),
            LastName = Read(ClaimTypes.Surname, "family_name"),
            Email = email,
            EmailConfirmed = true,
            PhoneNumberConfirmed = false,
            IsActive = true,
        };
        await AccountWrites.ExecuteAsync(db, token => CreateAsync(account, tenant, password: null, token),
            cancellationToken).ConfigureAwait(false);
        return account.Id;

        string Read(string standard, string alternative)
        {
            string? preferred = identity.FindFirst(standard)?.Value;
            return string.IsNullOrWhiteSpace(preferred)
                ? identity.FindFirst(alternative)?.Value ?? string.Empty
                : preferred;
        }
    }

    private async Task CreateAsync(GhaylUser user, string tenant, string? password, CancellationToken cancellationToken)
    {
        bool external = password is null;
        static CustomException Failure(bool externalAccount) =>
            externalAccount ? AccountScope.FailedToCreateUserFromPrincipal() : AccountScope.UnableToRegisterUser();
        cancellationToken.ThrowIfCancellationRequested();
        var created = password is null
            ? await userManager.CreateAsync(user).ConfigureAwait(false)
            : await userManager.CreateAsync(user, password).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            throw Failure(external);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var role = await userManager.AddToRoleAsync(user, RoleConstants.Basic).ConfigureAwait(false);
        if (!role.Succeeded)
        {
            throw Failure(external);
        }

        var groups = await db.Groups
            .Where(group => group.IsDefault && !group.IsDeleted && EF.Property<string>(group, "TenantId") == tenant)
            .Select(group => group.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var group in groups)
        {
            db.UserGroups.Add(UserGroup.Create(user.Id, group, external ? "ExternalAuth" : "System"));
        }

        user.RecordRegistered(tenant);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var registration = new UserRegisteredIntegrationEvent(
            Id: Guid.NewGuid(),
            OccurredOnUtc: DateTime.UtcNow,
            TenantId: tenant,
            CorrelationId: Guid.NewGuid().ToString("N"),
            Source: external ? "Identity.ExternalAuth" : "Identity",
            UserId: user.Id,
            Email: user.Email!,
            FirstName: user.FirstName ?? string.Empty,
            LastName: user.LastName ?? string.Empty);
        await outboxStore.AddAsync(registration, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> ConfirmEmailAsync(
        string userId, string code, string tenant, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string current = AccountWrites.Tenant(multiTenantContextAccessor, db);
        if (!string.Equals(current, tenant, StringComparison.Ordinal))
        {
            throw new UnauthorizedException().Localized<SharedResources>("Error.InvalidTenant");
        }

        var user = await AccountScope.Users(userManager, current)
            .SingleOrDefaultAsync(candidate => candidate.Id == userId && !candidate.EmailConfirmed, cancellationToken)
            .ConfigureAwait(false);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            throw AccountScope.EmailConfirmationError();
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!AccountLinks.TryDecode(code, out var token) ||
            !(await userManager.ConfirmEmailAsync(user, token).ConfigureAwait(false)).Succeeded)
        {
            // The link is untrusted. A rejection must never echo the stored address or submitted code.
            throw new CustomException(localizer["Identity.EmailConfirmationFailedFor"].Value,
                errors: null, System.Net.HttpStatusCode.BadRequest)
                .Localized<IdentityResources>("Identity.EmailConfirmationFailedFor");
        }

        return localizer["Identity.EmailConfirmed", user.Email];
    }

    public async Task AdminConfirmEmailAsync(string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        var user = await FindAsync(userId, tenant, cancellationToken).ConfigureAwait(false);
        if (user.EmailConfirmed)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(user.Email))
        {
            throw AccountScope.EmailConfirmationError();
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.EmailConfirmed = true;
        var result = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            user.EmailConfirmed = false;
            throw AccountScope.EmailConfirmationFailedWithErrors(user.Email,
                string.Join("; ", result.Errors.Select(error => error.Description)));
        }
    }

    public async Task ResendConfirmationEmailAsync(
        string userId, string origin, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        var user = await FindAsync(userId, tenant, cancellationToken).ConfigureAwait(false);
        if (user.EmailConfirmed)
        {
            throw AccountScope.EmailAlreadyConfirmed(user.Email ?? string.Empty);
        }

        await QueueConfirmationAsync(user, tenant, AccountLinks.Origin(origin), cancellationToken).ConfigureAwait(false);
    }

    private async Task<GhaylUser> FindAsync(string userId, string tenant, CancellationToken cancellationToken) =>
        await AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(user => user.Id == userId, cancellationToken).ConfigureAwait(false)
        ?? throw new NotFoundException().Localized<IdentityResources>("Identity.UserNotFoundById", userId);

    private async Task QueueConfirmationAsync(
        GhaylUser user, string tenant, Uri frontend, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(user.Email))
        {
            throw AccountScope.EmailConfirmationError();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var code = await userManager.GenerateEmailConfirmationTokenAsync(user).ConfigureAwait(false);
        var link = QueryHelpers.AddQueryString(new Uri(frontend, "/confirm-email").AbsoluteUri,
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                [QueryStringKeys.UserId] = user.Id,
                [QueryStringKeys.Code] = AccountLinks.Encode(code),
                [MultitenancyConstants.Identifier] = tenant,
            });

        var mail = AccountLinks.Message(user.Email, "Confirm Your Email Address", link);
        cancellationToken.ThrowIfCancellationRequested();
        jobService.Enqueue("email", () => mailService.SendAsync(mail, CancellationToken.None));
    }

    public async Task<string> ConfirmPhoneNumberAsync(
        string userId, string code, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        var user = await AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(candidate => candidate.Id == userId && !candidate.PhoneNumberConfirmed,
                cancellationToken).ConfigureAwait(false);
        if (user is null || string.IsNullOrWhiteSpace(user.PhoneNumber))
        {
            throw AccountScope.PhoneConfirmationError();
        }

        string phone = user.PhoneNumber;
        cancellationToken.ThrowIfCancellationRequested();
        if (!AccountLinks.TryDecode(code, out var token) ||
            !(await userManager.ChangePhoneNumberAsync(user, phone, token).ConfigureAwait(false)).Succeeded)
        {
            throw AccountScope.PhoneConfirmationFailedFor(phone);
        }

        return localizer["Identity.PhoneConfirmed", phone];
    }
}
