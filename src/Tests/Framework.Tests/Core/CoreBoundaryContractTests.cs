using System.Reflection;
using System.Security.Claims;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Core.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using Xunit;

namespace GhaylStack.Framework.Tests.Core.Compatibility;

public sealed class CoreBoundaryContractTests
{
    [Fact]
    public void MarkersRemainEmptyAndDomainBasesStayInsideTheTenantBoundary()
    {
        Assert.Equal("GhaylStack.Framework.Core", typeof(IGhaylCore).Assembly.GetName().Name);
        Assert.True(typeof(IGhaylCore).IsInterface);
        Assert.True(typeof(IGlobalEntity).IsInterface);
        Assert.Empty(typeof(IGhaylCore).GetMembers());
        Assert.Empty(typeof(IGlobalEntity).GetMembers());
        Assert.False(typeof(IGlobalEntity).IsAssignableFrom(typeof(BaseEntity<Guid>)));
        Assert.False(typeof(IGlobalEntity).IsAssignableFrom(typeof(AggregateRoot<Guid>)));
        Assert.True(typeof(SharedResources).IsSealed);
    }

    [Fact]
    public void AuditAndTenancyContractsKeepReadOnlyTimestampsAndOptionalActorIdentifiers()
    {
        ReadOnly<IHasTenant, string>(nameof(IHasTenant.TenantId));
        ReadOnly<IAuditableEntity, DateTimeOffset>(nameof(IAuditableEntity.CreatedOnUtc));
        ReadOnly<IAuditableEntity, string>(nameof(IAuditableEntity.CreatedBy), optional: true);
        ReadOnly<IAuditableEntity, DateTimeOffset?>(nameof(IAuditableEntity.LastModifiedOnUtc), optional: true);
        ReadOnly<IAuditableEntity, string>(nameof(IAuditableEntity.LastModifiedBy), optional: true);
        ReadOnly<ISoftDeletable, bool>(nameof(ISoftDeletable.IsDeleted));
        ReadOnly<ISoftDeletable, DateTimeOffset?>(nameof(ISoftDeletable.DeletedOnUtc), optional: true);
        ReadOnly<ISoftDeletable, string>(nameof(ISoftDeletable.DeletedBy), optional: true);
    }

    [Fact]
    public void UserAndRequestPropertiesPreserveRequiredAndOptionalValues()
    {
        ReadOnly<IAppUser, string>(nameof(IAppUser.FirstName), optional: true);
        ReadOnly<IAppUser, string>(nameof(IAppUser.LastName), optional: true);
        ReadOnly<IAppUser, string>(nameof(IAppUser.RefreshToken), optional: true);
        ReadOnly<IAppUser, Uri>(nameof(IAppUser.ImageUrl), optional: true);
        ReadOnly<IAppUser, bool>(nameof(IAppUser.IsActive));
        ReadOnly<IAppUser, DateTime>(nameof(IAppUser.RefreshTokenExpiryTime));
        ReadOnly<ICurrentUser, string>(nameof(ICurrentUser.Name), optional: true);
        ReadOnly<IRequestContext, string>(nameof(IRequestContext.IpAddress), optional: true);
        ReadOnly<IRequestContext, string>(nameof(IRequestContext.UserAgent), optional: true);
        ReadOnly<IRequestContext, string>(nameof(IRequestContext.Origin), optional: true);
        ReadOnly<IRequestContext, string>(nameof(IRequestContext.ClientId));
    }

    [Fact]
    public void CurrentIdentityAndInitializationHaveSeparateNamedContracts()
    {
        Method<ICurrentUser>(nameof(ICurrentUser.GetUserId), typeof(Guid));
        Method<ICurrentUser>(nameof(ICurrentUser.GetUserEmail), typeof(string), optional: true);
        Method<ICurrentUser>(nameof(ICurrentUser.GetTenant), typeof(string), optional: true);
        Method<ICurrentUser>(nameof(ICurrentUser.GetUserClaims), typeof(IEnumerable<Claim>), optional: true);
        Method<ICurrentUser>(nameof(ICurrentUser.IsAuthenticated), typeof(bool));
        Method<ICurrentUser>(nameof(ICurrentUser.IsInRole), typeof(bool), argument: (typeof(string), "role"));
        Method<ICurrentUserInitializer>(nameof(ICurrentUserInitializer.SetCurrentUser), typeof(void),
            argument: (typeof(ClaimsPrincipal), "user"));
        Method<ICurrentUserInitializer>(nameof(ICurrentUserInitializer.SetCurrentUserId), typeof(void),
            argument: (typeof(string), "userId"));
    }

    [Fact]
    public void ErrorReadersCannotOverwriteStatusDetailsOrLocalization()
    {
        ReadOnly<CustomException, System.Net.HttpStatusCode>(nameof(CustomException.StatusCode));
        ReadOnly<CustomException, IReadOnlyList<string>>(nameof(CustomException.ErrorMessages));
        ReadOnly<CustomException, string>(nameof(CustomException.MessageKey), optional: true);
        ReadOnly<CustomException, IReadOnlyList<object>>(nameof(CustomException.MessageArgs));
        ReadOnly<CustomException, Type>(nameof(CustomException.ResourceSource), optional: true);
        Assert.False(typeof(CustomException).IsSealed);
        Assert.False(typeof(NotFoundException).IsSealed);
        Assert.False(typeof(UnauthorizedException).IsSealed);
        Assert.False(typeof(ForbiddenException).IsSealed);
        Assert.True(typeof(LocalizedKeyNotFoundException).IsSealed);
        Assert.True(typeof(LocalizedUnauthorizedAccessException).IsSealed);
    }

    private static void ReadOnly<T, TValue>(string name, bool optional = false)
    {
        PropertyInfo? property = typeof(T).GetProperty(name);
        Assert.NotNull(property);
        Assert.Equal(typeof(TValue), property.PropertyType);
        Assert.NotNull(property.GetGetMethod());
        Assert.Null(property.GetSetMethod());
        Assert.Equal(optional ? NullabilityState.Nullable : NullabilityState.NotNull,
            new NullabilityInfoContext().Create(property).ReadState);
    }

    private static void Method<T>(string name, Type result, bool optional = false, (Type Type, string Name)? argument = null)
    {
        var method = typeof(T).GetMethod(name);
        Assert.NotNull(method);
        Assert.Equal(result, method.ReturnType);
        Assert.Equal(optional ? NullabilityState.Nullable : NullabilityState.NotNull,
            new NullabilityInfoContext().Create(method.ReturnParameter).ReadState);

        if (argument is { } expected)
        {
            var parameter = Assert.Single(method.GetParameters());
            Assert.Equal(expected.Name, parameter.Name);
            Assert.Equal(expected.Type, parameter.ParameterType);
        }
        else
        {
            Assert.Empty(method.GetParameters());
        }
    }
}
