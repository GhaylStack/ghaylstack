using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using Microsoft.AspNetCore.Identity;
using NSubstitute;

namespace Identity.Tests.Services;

/// <summary>
/// RoleManager reports a failed create/update/delete (duplicate name, concurrency, store error)
/// through <see cref="IdentityResult.Succeeded"/>, not by throwing. RoleService must surface that
/// failure instead of answering with a role that was never written.
/// </summary>
public sealed class RoleServiceIdentityResultTests : IDisposable
{
    private static readonly IdentityError DuplicateName = new()
    {
        Code = nameof(IdentityErrorDescriber.DuplicateRoleName),
        Description = "Role name 'Managers' is already taken.",
    };

    private readonly RoleManager<GhaylRole> _roleManager = Substitute.For<RoleManager<GhaylRole>>(
        Substitute.For<IRoleStore<GhaylRole>>(), null, null, null, null);

    private readonly IdentityDbContext _context;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants =
        Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
    private readonly ICurrentUser _actor = Substitute.For<ICurrentUser>();

    public RoleServiceIdentityResultTests()
    {
        const string tenantId = "role-writes";
        // Use the framework's lookup rules. A substitute returns an empty key
        // for every name and would make arbitrary roles collide with Admin.
        var normalizer = new UpperInvariantLookupNormalizer();
        _roleManager.NormalizeKey(Arg.Any<string>()).Returns(call => normalizer.NormalizeName(call.Arg<string>()));
        _actor.GetTenant().Returns(tenantId);
        _tenants.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(
            new AppTenantInfo { Id = tenantId, Identifier = tenantId }));
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        _context = new IdentityDbContext(_tenants, options, Options.Create(new DatabaseOptions()),
            Substitute.For<IHostEnvironment>());
        _context.Database.OpenConnection();
        _context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _roleManager.Dispose();
        _context.Dispose();
    }

    private RoleService CreateSut() =>
        new(_roleManager, _context, _tenants, _actor, Substitute.For<IUserPermissionService>());

    [Theory]
    [InlineData("admin")]
    [InlineData("BASIC")]
    public async Task ReservedNameIsRejectedBeforeCallingIdentity(string name)
    {
        var error = await Should.ThrowAsync<CustomException>(
            () => CreateSut().CreateOrUpdateRoleAsync(string.Empty, name, "reserved"));

        error.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await _roleManager.DidNotReceive().CreateAsync(Arg.Any<GhaylRole>());
    }

    [Fact]
    public async Task MismatchedTenantCannotWriteThroughRoleManager()
    {
        _actor.GetTenant().Returns("different-tenant");

        await Should.ThrowAsync<NotFoundException>(
            () => CreateSut().CreateOrUpdateRoleAsync(string.Empty, "Managers", "denied"));

        await _roleManager.DidNotReceive().CreateAsync(Arg.Any<GhaylRole>());
    }

    [Fact]
    public async Task CreateOrUpdateRoleAsync_Should_Throw_When_CreateFails()
    {
        _roleManager.CreateAsync(Arg.Any<GhaylRole>()).Returns(IdentityResult.Failed(DuplicateName));

        var ex = await Should.ThrowAsync<CustomException>(
            () => CreateSut().CreateOrUpdateRoleAsync(string.Empty, "Managers", "duplicate"));

        ex.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        ex.ErrorMessages.ShouldContain(DuplicateName.Description);
    }

    [Fact]
    public async Task CreateOrUpdateRoleAsync_Should_Throw_When_UpdateFails()
    {
        var role = new GhaylRole("Sales", "existing role");
        _roleManager.FindByIdAsync(role.Id).Returns(role);
        _roleManager.UpdateAsync(role).Returns(IdentityResult.Failed(DuplicateName));

        var ex = await Should.ThrowAsync<CustomException>(
            () => CreateSut().CreateOrUpdateRoleAsync(role.Id, "Managers", "rename onto a taken name"));

        ex.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        ex.ErrorMessages.ShouldContain(DuplicateName.Description);
    }

    [Fact]
    public async Task CreateOrUpdateRoleAsync_Should_ReturnRole_When_CreateSucceeds()
    {
        _roleManager.CreateAsync(Arg.Any<GhaylRole>()).Returns(IdentityResult.Success);

        var dto = await CreateSut().CreateOrUpdateRoleAsync(string.Empty, "Managers", "new role");

        dto.Name.ShouldBe("Managers");
        dto.Id.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task DeleteRoleAsync_Should_Throw_When_DeleteFails()
    {
        var role = new GhaylRole("Sales", "existing role");
        var concurrency = new IdentityError
        {
            Code = nameof(IdentityErrorDescriber.ConcurrencyFailure),
            Description = "Optimistic concurrency failure, object has been modified.",
        };
        _roleManager.FindByIdAsync(role.Id).Returns(role);
        _roleManager.DeleteAsync(role).Returns(IdentityResult.Failed(concurrency));

        var ex = await Should.ThrowAsync<CustomException>(() => CreateSut().DeleteRoleAsync(role.Id));

        ex.ErrorMessages.ShouldContain(concurrency.Description);
        await _roleManager.Received(1).DeleteAsync(role);
    }
}
