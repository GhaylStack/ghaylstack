using System.Linq.Expressions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SearchUsers;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Users.SearchUsers;

public sealed class SearchUsersQueryHandler(
    UserManager<GhaylUser> userManager,
    IdentityDbContext dbContext,
    IRequestContext requestContext)
    : IQueryHandler<SearchUsersQuery, PagedResponse<UserDto>>
{
    public ValueTask<PagedResponse<UserDto>> Handle(SearchUsersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var origin = requestContext.Origin;
        var projected = Order(Filter(query), query.Sort).Select(user => new UserDto
        {
            Id = user.Id,
            UserName = user.UserName,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email,
            EmailConfirmed = user.EmailConfirmed,
            PhoneNumber = user.PhoneNumber,
            IsActive = user.IsActive,
            ImageUrl = DisplayImage(user.ImageUrl, origin)
        });

        return new(projected.ToPagedResponseAsync(query, cancellationToken));
    }

    private IQueryable<GhaylUser> Filter(SearchUsersQuery query)
    {
        var tenantId = dbContext.TenantInfo?.Id;
        var users = userManager.Users.AsNoTracking();
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            return users.Where(_ => false);
        }

        users = users.Where(user => EF.Property<string>(user, "TenantId") == tenantId);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            users = Match(users, query.Search.Trim());
        }

        if (query.IsActive is bool active)
        {
            users = users.Where(user => user.IsActive == active);
        }

        if (query.EmailConfirmed is bool confirmed)
        {
            users = users.Where(user => user.EmailConfirmed == confirmed);
        }

        if (!string.IsNullOrWhiteSpace(query.RoleId))
        {
            var roleId = query.RoleId;
            var members = from role in dbContext.Roles
                          join link in dbContext.UserRoles on role.Id equals link.RoleId
                          where role.Id == roleId && EF.Property<string>(role, "TenantId") == tenantId
                          select link.UserId;
            users = users.Where(user => members.Contains(user.Id));
        }

        return users;
    }

    private IQueryable<GhaylUser> Match(IQueryable<GhaylUser> users, string term)
    {
        // Treat wildcard characters in a directory search as literal user input.
        const string Escape = "~";
        var literal = term.Replace(Escape, "~~", StringComparison.Ordinal)
            .Replace("%", "~%", StringComparison.Ordinal)
            .Replace("_", "~_", StringComparison.Ordinal)
            .Replace("[", "~[", StringComparison.Ordinal);
        var pattern = "%" + literal + "%";

        if (dbContext.Database.IsNpgsql())
        {
            return users.Where(user =>
                EF.Functions.ILike(user.FirstName!, pattern, Escape) ||
                EF.Functions.ILike(user.LastName!, pattern, Escape) ||
                EF.Functions.ILike(user.Email!, pattern, Escape) ||
                EF.Functions.ILike(user.UserName!, pattern, Escape));
        }

        if (dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer")
        {
            const string Collation = "Latin1_General_100_CI_AS_SC";
            return users.Where(user =>
                EF.Functions.Like(EF.Functions.Collate(user.FirstName!, Collation), pattern, Escape) ||
                EF.Functions.Like(EF.Functions.Collate(user.LastName!, Collation), pattern, Escape) ||
                EF.Functions.Like(EF.Functions.Collate(user.Email!, Collation), pattern, Escape) ||
                EF.Functions.Like(EF.Functions.Collate(user.UserName!, Collation), pattern, Escape));
        }

        return users.Where(user =>
            EF.Functions.Like(user.FirstName, pattern, Escape) ||
            EF.Functions.Like(user.LastName, pattern, Escape) ||
            EF.Functions.Like(user.Email, pattern, Escape) ||
            EF.Functions.Like(user.UserName, pattern, Escape));
    }

    private static IOrderedQueryable<GhaylUser> Order(IQueryable<GhaylUser> users, string? sort)
    {
        IOrderedQueryable<GhaylUser>? ordered = null;
        foreach (var field in sort?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [])
        {
            bool descending = field[0] == '-';
            var key = descending ? field[1..].TrimStart() : field;
            ordered = key.ToUpperInvariant() switch
            {
                "LASTNAME" => Apply(users, ordered, descending, user => user.LastName),
                "EMAIL" => Apply(users, ordered, descending, user => user.Email),
                "USERNAME" => Apply(users, ordered, descending, user => user.UserName),
                "ISACTIVE" => Apply(users, ordered, descending, user => user.IsActive),
                _ => Apply(users, ordered, descending, user => user.FirstName)
            };
        }

        // Equal display fields must not move rows between adjacent pages.
        ordered ??= users.OrderBy(user => user.FirstName).ThenBy(user => user.LastName);
        return ordered.ThenBy(user => user.Id);
    }

    private static IOrderedQueryable<GhaylUser> Apply<T>(
        IQueryable<GhaylUser> users,
        IOrderedQueryable<GhaylUser>? ordered,
        bool descending,
        Expression<Func<GhaylUser, T>> selector) =>
        (ordered, descending) switch
        {
            (null, false) => users.OrderBy(selector),
            (null, true) => users.OrderByDescending(selector),
            ({ } prior, false) => prior.ThenBy(selector),
            ({ } prior, true) => prior.ThenByDescending(selector)
        };

    private static string? DisplayImage(Uri? image, string? origin)
    {
        if (image is null || string.IsNullOrWhiteSpace(image.OriginalString)
            || image.OriginalString.Length != image.OriginalString.Trim().Length
            || image.OriginalString.Any(char.IsControl))
        {
            return null;
        }

        if (image.IsAbsoluteUri)
        {
            return IsWebAddress(image) ? image.OriginalString : null;
        }

        var path = image.OriginalString;
        int suffix = path.AsSpan().IndexOfAny('?', '#');
        var decoded = Uri.UnescapeDataString(suffix >= 0 ? path[..suffix] : path);
        if (decoded.Trim('/').Length == 0
            || decoded.StartsWith("//", StringComparison.Ordinal)
            || decoded.Contains('\\', StringComparison.Ordinal)
            || decoded.Any(char.IsControl)
            || decoded.Split('/').Any(part => part is "." or ".."))
        {
            return null;
        }

        return Uri.TryCreate(origin, UriKind.Absolute, out var root) && IsWebAddress(root)
            ? root.GetLeftPart(UriPartial.Authority) + "/" + path.TrimStart('/')
            : path;
    }

    private static bool IsWebAddress(Uri address) =>
        address.Scheme is "http" or "https" && address.UserInfo.Length == 0 && address.Host.Length != 0;
}
