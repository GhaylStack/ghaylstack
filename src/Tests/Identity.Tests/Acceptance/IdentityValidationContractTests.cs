using System.Globalization;
using FluentValidation;
using FluentValidation.Internal;
using FluentValidation.Results;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;

namespace Identity.Tests.Acceptance;

public sealed class IdentityValidationContractTests
{
    [Fact]
    public void Discovery_and_omitted_values_preserve_the_public_command_contract()
    {
        var type = typeof(UpdatePermissionsCommandValidator);
        Assert.True(type.IsPublic && type.IsSealed);
        Assert.Equal(typeof(AbstractValidator<UpdatePermissionsCommand>), type.BaseType);
        Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
        Assert.Contains(AssemblyScanner.FindValidatorsInAssembly(type.Assembly),
            entry => entry.ValidatorType == type && entry.InterfaceType == typeof(IValidator<UpdatePermissionsCommand>));

        var validator = new UpdatePermissionsCommandValidator();
        Assert.Equal(new[] { "RoleId", "Permissions" },
            validator.CreateDescriptor().GetMembersWithValidators().Select(group => group.Key));
        Assert.Throws<InvalidOperationException>(() => validator.Validate((UpdatePermissionsCommand)null!));
        var omitted = new UpdatePermissionsCommand();
        var separate = new UpdatePermissionsCommand { RoleId = "demo" };
        Assert.Null(omitted.RoleId);
        Assert.Empty(omitted.Permissions);
        Assert.NotSame(omitted.Permissions, separate.Permissions);
        omitted.Permissions.Add("synthetic");
        Assert.Empty(separate.Permissions);
        Assert.True(validator.Validate(separate).IsValid);
        Assert.True(validator.Validate(new UpdatePermissionsCommand { RoleId = "demo", Permissions = [] }).IsValid);
        Check(validator.Validate(new UpdatePermissionsCommand()), null, failRole: true, failPermissions: false);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\t")]
    [InlineData(" \n\r ")]
    [InlineData("\u00a0\u2003\u3000")]
    public async Task Blank_role_and_absent_list_report_distinct_ordered_native_failures(string? role)
    {
        var validator = new UpdatePermissionsCommandValidator();
        var original = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var locale in new[] { "en-US", "ar-OM" })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                await CheckBoth(validator, new UpdatePermissionsCommand { RoleId = role!, Permissions = null! },
                    failRole: true, failPermissions: true);
                await CheckBoth(validator, new UpdatePermissionsCommand { RoleId = role! },
                    failRole: true, failPermissions: false);
                await CheckBoth(validator, new UpdatePermissionsCommand { RoleId = "operator", Permissions = null! },
                    failRole: false, failPermissions: true);
                await CheckBoth(validator, new UpdatePermissionsCommand { RoleId = "  demo  " },
                    failRole: false, failPermissions: false);
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Fact]
    public async Task Entries_are_opaque_and_caller_changes_are_preserved_on_revalidation()
    {
        var validator = new UpdatePermissionsCommandValidator();
        foreach (var role in new[] { "  mixed-حقل  ", Guid.Empty.ToString(), new string('r', 8192), "\u200d" })
        {
            List<string> entries = ["unknown.Read", "duplicate", "", " \t ", null!, "duplicate", "UNKNOWN.Read"];
            var request = new UpdatePermissionsCommand { RoleId = role, Permissions = entries };
            await CheckBoth(validator, request, failRole: false, failPermissions: false);
            entries.Clear();
            await CheckBoth(validator, request, failRole: false, failPermissions: false);
            entries.AddRange(Enumerable.Repeat("offline.test", 2048));
            entries.Insert(8, null!);
            await CheckBoth(validator, request, failRole: false, failPermissions: false);
        }
    }

    [Fact]
    public void Selection_and_cascade_keep_the_collection_error_at_the_root_property()
    {
        var validator = new UpdatePermissionsCommandValidator();
        var request = new UpdatePermissionsCommand { RoleId = "\t", Permissions = null! };
        Check(validator.Validate(request, options => options.IncludeProperties(x => x.RoleId)), "\t", true, false);
        Check(validator.Validate(request, options => options.IncludeProperties(x => x.Permissions)), "\t", false, true);
        Check(validator.Validate(request, options => options.IncludeProperties("Permissions", "RoleId")), "\t", true, true);
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(request), "\t", true, true);
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(request), "\t", true, false);
        validator.RuleLevelCascadeMode = CascadeMode.Continue;
        Check(validator.Validate(request), "\t", true, false);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        Check(validator.Validate(request), "\t", true, true);
    }

    [Fact]
    public async Task Pre_cancellation_propagates_and_does_not_poison_the_validator()
    {
        var validator = new UpdatePermissionsCommandValidator();
        var request = new UpdatePermissionsCommand { Permissions = null! };
        var cancelled = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(request, cancelled));
        Assert.Equal(cancelled, error.CancellationToken);
        await CheckBoth(validator, request, failRole: true, failPermissions: true);
        await CheckBoth(validator, new UpdatePermissionsCommand { RoleId = "test" }, false, false);
    }

    private static async Task CheckBoth(UpdatePermissionsCommandValidator validator, UpdatePermissionsCommand request,
        bool failRole, bool failPermissions)
    {
        var role = request.RoleId;
        var list = request.Permissions;
        var snapshot = list?.ToArray();

        void CheckCall(ValidationResult result)
        {
            Check(result, role, failRole, failPermissions);
            Assert.Same(role, request.RoleId);
            Assert.Same(list, request.Permissions);
            Assert.Equal(snapshot, request.Permissions?.ToArray());
        }

        CheckCall(Synchronous(validator, request));
        CheckCall(await validator.ValidateAsync(request, TestContext.Current.CancellationToken).ConfigureAwait(true));
    }

    private static ValidationResult Synchronous(UpdatePermissionsCommandValidator validator,
        UpdatePermissionsCommand request) => validator.Validate(request);

    private static void Check(ValidationResult result, string? role, bool failRole, bool failPermissions)
    {
        int index = 0;
        if (failRole)
        {
            CheckFailure(result.Errors[index++], "RoleId", "Role Id", role, "NotEmptyValidator");
        }
        if (failPermissions)
        {
            CheckFailure(result.Errors[index++], "Permissions", "Permissions", null, "NotNullValidator");
        }
        Assert.Equal(index, result.Errors.Count);
        Assert.Equal(index == 0, result.IsValid);
    }

    private static void CheckFailure(ValidationFailure failure, string path, string display, string? attempted, string code)
    {
        Assert.Equal(path, failure.PropertyName);
        Assert.Equal(code, failure.ErrorCode);
        Assert.Equal(attempted, failure.AttemptedValue);
        Assert.Equal(Severity.Error, failure.Severity);
        Assert.Null(failure.CustomState);
        var args = failure.FormattedMessagePlaceholderValues;
        Assert.Equal(path, args["PropertyPath"]);
        Assert.Equal(display, args["PropertyName"]);
        Assert.Equal(attempted, args["PropertyValue"]);
        var template = ValidatorOptions.Global.LanguageManager.GetString(code, CultureInfo.CurrentUICulture);
        var formatter = new MessageFormatter().AppendPropertyName(display).AppendPropertyValue(attempted);
        Assert.Equal(formatter.BuildMessage(template), failure.ErrorMessage);
    }
}
