using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetTenantSessions;
using GhaylStack.Modules.Identity.Contracts.v1.Users.RegisterUser;
using GhaylStack.Modules.Identity.Contracts.v1.Users.UpdateUser;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using Shouldly;
using Xunit;

namespace Architecture.Tests;

public sealed class PublicContractDefaultsTests
{
    private static T Read<T>(string json = "{}") where T : class =>
        JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web)
        ?? throw new JsonException(typeof(T).Name);

    [Fact]
    public void OmittingPermissionsNeverSharesAnEarlierRequestsSelection()
    {
        var first = Read<UpdatePermissionsCommand>();
        first.Permissions.ShouldBeEmpty();
        first.Permissions.Add("Permissions.AuditTrails.View");
        var second = Read<UpdatePermissionsCommand>();
        second.Permissions.ShouldBeEmpty();
        second.RoleId.ShouldBeNull();
        Read<UpdatePermissionsCommand>("""{"roleId":"reader","permissions":["read"]}""")
            .Permissions.ShouldHaveSingleItem().ShouldBe("read");
    }

    [Fact]
    public void MissingUploadPropertiesDoNotReuseAnotherPayload()
    {
        var previous = Read<FileUploadRequest>();
        previous.Data.Add(42);
        var next = Read<FileUploadRequest>();
        next.Data.ShouldBeEmpty();
        next.FileName.ShouldBeNull();
        next.ContentType.ShouldBeNull();
        Read<FileUploadRequest>("""{"data":[0,255]}""").Data.ShouldBe(new byte[] { 0, 255 });
    }

    [Fact]
    public void MissingRegistrationFieldsAreDistinctFromAnExplicitEmptyPassword()
    {
        var missing = Read<RegisterUserCommand>();
        missing.Email.ShouldBeNull();
        missing.Password.ShouldBeNull();
        missing.ConfirmPassword.ShouldBeNull();
        missing.Origin.ShouldBeNull();
        Read<RegisterUserCommand>("""{"password":""}""").Password.ShouldBe(string.Empty);
        var patch = Read<UpdateUserCommand>();
        patch.Id.ShouldBeNull();
        patch.DeleteCurrentImage.ShouldBeFalse();
        patch.Locale.ShouldBeNull();
    }

    [Fact]
    public void ActivityAndSecurityFieldsHonorExplicitFalseAndAbsentValues()
    {
        var account = Read<UserDto>();
        account.IsActive.ShouldBeTrue();
        account.EmailConfirmed.ShouldBeFalse();
        account.TwoFactorEnabled.ShouldBeFalse();
        Read<UserDto>("""{"isActive":false}""").IsActive.ShouldBeFalse();
        var status = Read<TenantStatusDto>();
        status.IsActive.ShouldBeFalse();
        status.HasConnectionString.ShouldBeFalse();
        status.ExpiryState.ShouldBe("Active");
        var transition = Read<TenantLifecycleResultDto>();
        transition.Message.ShouldBe(string.Empty);
        transition.ValidUpto.ShouldBeNull();
        transition.IsActive.ShouldBeFalse();
    }

    [Fact]
    public void IssuerIsRequiredEvenThoughOmissionUsesTheApplicationName()
    {
        var options = Read<TwoFactorOptions>();
        options.Issuer.ShouldBe("GhaylStack");
        var invalid = Read<TwoFactorOptions>("""{"issuer":" "}""");
        var errors = new List<ValidationResult>();
        Validator.TryValidateObject(invalid, new ValidationContext(invalid), errors, true).ShouldBeFalse();
        errors.ShouldHaveSingleItem().MemberNames.ShouldContain(nameof(TwoFactorOptions.Issuer));
    }

    [Fact]
    public void PagingAndFiltersRemainSpecificToEachReadContract()
    {
        var sessions = Read<GetTenantSessionsQuery>();
        (sessions.PageNumber, sessions.PageSize).ShouldBe((1, 50));
        sessions.IncludeInactive.ShouldBeFalse();
        sessions.Search.ShouldBeNull();
        var tickets = Read<SearchTicketsQuery>();
        (tickets.PageNumber, tickets.PageSize).ShouldBe((1, 20));
        tickets.Priority.ShouldBeNull();
        tickets.Status.ShouldBeNull();
        tickets.OverdueOnly.ShouldBeFalse();
        var explicitFilter = Read<SearchTicketsQuery>("""{"status":"Open","priority":0,"pageSize":5}""");
        explicitFilter.Status.ShouldBe(TicketStatus.Open);
        explicitFilter.Priority.ShouldBe(TicketPriority.Low);
        explicitFilter.PageSize.ShouldBe(5);
    }

    [Fact]
    public void ExistingStatusIdentifiersRetainTheirOrdinalAndStringForms()
    {
        AssertNames<TicketPriority>("Low", "Medium", "High", "Critical");
        AssertNames<TicketStatus>("Open", "InProgress", "Resolved", "Closed");
        AssertNames<ImpersonationGrantStatus>("Active", "Ended", "Revoked", "Expired");
    }

    private static void AssertNames<T>(params string[] names) where T : struct, Enum
    {
        for (int i = 0; i < names.Length; i++)
        {
            var value = (T)Enum.ToObject(typeof(T), i);
            JsonSerializer.Serialize(value).ShouldBe(JsonSerializer.Serialize(names[i]));
            JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(i)).ShouldBe(value);
        }
    }

    [Fact]
    public void StandaloneAuditFlagsRoundTripBothNamesAndStoredMasks()
    {
        var flags = AuditTag.PiiMasked | AuditTag.Authorization;
        JsonSerializer.Serialize(flags).ShouldBe("65");
        JsonSerializer.Deserialize<AuditTag>("65").ShouldBe(flags);
        JsonSerializer.Deserialize<AuditTag>("\"PiiMasked, Authorization\"").ShouldBe(flags);
        JsonSerializer.Serialize(BodyCapture.Both).ShouldBe("3");
        JsonSerializer.Deserialize<BodyCapture>("3").ShouldBe(BodyCapture.Request | BodyCapture.Response);
        ((int)ExceptionArea.Unknown).ShouldBe(255);
        Should.Throw<JsonException>(() => JsonSerializer.Deserialize<AuditTag>("true"));
    }

    [Fact]
    public void AuditRetentionAndOptOutRemainConstrained()
    {
        var policy = Read<AuditRetentionOptions>();
        (policy.ActivityRetentionDays, policy.EntityChangeRetentionDays).ShouldBe((30, 90));
        (policy.SecurityRetentionDays, policy.ExceptionRetentionDays).ShouldBe((365, 180));
        policy.DeleteBatchSize.ShouldBe(5000);
        var usage = typeof(NoAuditAttribute).GetCustomAttribute<AttributeUsageAttribute>().ShouldNotBeNull();
        usage.ValidOn.ShouldBe(AttributeTargets.Method | AttributeTargets.Class);
        usage.AllowMultiple.ShouldBeFalse();
        usage.Inherited.ShouldBeTrue();
    }
}
