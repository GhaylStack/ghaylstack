using System.Globalization;
using System.Reflection;
using System.Runtime.Loader;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using FluentValidation;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.GetImpersonationGrants;
using GhaylStack.Modules.Identity.Contracts.v1.Permissions.GetPermissionCatalog;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.GetImpersonationGrants;
using GhaylStack.Modules.Identity.Features.v1.Permissions.GetPermissionCatalog;
using GhaylStack.Modules.Identity.Features.v1.Users;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using Identity.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Identity.Tests.Acceptance;

public sealed class PrincipalPolicyContractTests
{
    [Fact]
    public async Task Catalog_checks_the_query_before_reading_tenant_state_even_when_canceled()
    {
        var handler = new GetPermissionCatalogQueryHandler(null!);
        var ct = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAsync<ArgumentNullException>(async () => await handler.Handle(null!, ct));
        Assert.Equal("query", error.ParamName);
        await Assert.ThrowsAsync<NullReferenceException>(async () =>
            await handler.Handle(new GetPermissionCatalogQuery(), ct));
    }

    [Fact]
    public async Task Catalog_preserves_two_read_only_views_per_registration_snapshot()
    {
        // Keep the test registrations private to this copy of the registry and its consumer.
        var isolation = new AssemblyLoadContext("Principal policy", isCollectible: true);
        try
        {
            isolation.LoadFromAssemblyPath(typeof(PermissionConstants).Assembly.Location);
            isolation.LoadFromAssemblyPath(typeof(GetPermissionCatalogQueryHandler).Assembly.Location);
            var test = typeof(PrincipalPolicyContractTests);
            var isolated = isolation.LoadFromAssemblyPath(test.Assembly.Location).GetType(test.FullName!, true)!;
            Assert.NotSame(test, isolated);
            var exercise = isolated.GetMethod(nameof(CheckCatalog), BindingFlags.NonPublic | BindingFlags.Static)!;
            await exercise.CreateDelegate<Func<Task>>()();
        }
        finally
        {
            isolation.Unload();
        }
    }

    private static async Task CheckCatalog()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddMultiTenant<AppTenantInfo>();
        using var provider = services.BuildServiceProvider();
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var handler = new GetPermissionCatalogQueryHandler(accessor);
        var query = new GetPermissionCatalogQuery();
        var canceled = new CancellationToken(canceled: true);
        Assert.Empty(PermissionConstants.All);
        var empty = await handler.Handle(query, canceled);
        Assert.Empty(empty);

        var platform = new GhaylPermission("First", "List", "Host", IsRoot: true);
        var ordinary = new GhaylPermission("View user accounts", "View", "Users", IsBasic: true);
        PermissionConstants.Register([platform, ordinary,
            new GhaylPermission("Second", "Edit", "Host", IsRoot: true),
            new GhaylPermission("قراءة الأدوار", "View", "Roles")]);
        var users = new PermissionCatalogEntryDto("Permissions.Users.View", "View Users", "Users", "View", true, false);
        var roles = new PermissionCatalogEntryDto("Permissions.Roles.View", "قراءة الأدوار", "Roles", "View", false, false);
        var first = new PermissionCatalogEntryDto("Permissions.Host.List", "First", "Host", "List", false, true);
        var second = new PermissionCatalogEntryDto("Permissions.Host.Edit", "Second", "Host", "Edit", false, true);
        var result = handler.Handle(query, canceled);
        Assert.True(result.IsCompletedSuccessfully);
        var local = await result;
        Assert.Equal(new[] { users, roles }, local);
        var localList = Assert.IsAssignableFrom<IList<PermissionCatalogEntryDto>>(local);
        Assert.Throws<NotSupportedException>(() => localList.Clear());
        foreach (var id in new[] { "Root", "root ", " root", "acme" })
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo(id, "root"));
            Assert.Same(local, await handler.Handle(query, canceled));
        }

        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("root", "alias"));
        var root = await handler.Handle(query, canceled);
        Assert.Equal(new[] { users, roles, first, second }, root);
        var rootList = Assert.IsAssignableFrom<IList<PermissionCatalogEntryDto>>(root);
        Assert.Throws<NotSupportedException>(() => rootList.Clear());
        PermissionConstants.Register([ordinary with { IsRoot = true }]);
        Assert.Same(root, await new GetPermissionCatalogQueryHandler(accessor).Handle(query, canceled));

        PermissionConstants.Register([new GhaylPermission("Later", "Review", "Catalog")]);
        var later = new PermissionCatalogEntryDto("Permissions.Catalog.Review", "Later", "Catalog", "Review", false, false);
        Assert.Equal(new[] { users, roles, later, first, second }, await handler.Handle(query, canceled));
        setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("acme", "root"));
        Assert.Equal(new[] { users, roles, later }, await handler.Handle(query, canceled));
        Assert.Empty(empty);
        Assert.Equal(new[] { users, roles }, local);
        Assert.Equal(new[] { users, roles, first, second }, root);
    }

    [Fact]
    public void Grant_limits_are_inclusive_and_other_filters_remain_opaque()
    {
        const int maximum = GetImpersonationGrantsQueryValidator.MaxTake;
        Assert.Equal(500, maximum);
        Assert.Throws<ArgumentNullException>("localizer", () => new GetImpersonationGrantsQueryValidator(null!));
        var validator = new GetImpersonationGrantsQueryValidator(SharedResourcesLocalizerFactory.Create());
        var request = new GetImpersonationGrantsQuery(ImpersonatedTenantId: " ", ActorUserId: "");
        Assert.Equal(100, request.Take);
        Assert.True(validator.Validate(request).IsValid);
        Assert.True(validator.Validate(request with { Take = 1 }).IsValid);
        Assert.True(validator.Validate(request with { Take = maximum }).IsValid);
        foreach (var take in new[] { 0, -1, int.MinValue })
        {
            var error = Assert.Single(validator.Validate(request with { Take = take }).Errors);
            Assert.Equal("Take", error.PropertyName);
            Assert.Equal("GreaterThanValidator", error.ErrorCode);
            Assert.Equal(take, error.AttemptedValue);
            Assert.Equal(0, error.FormattedMessagePlaceholderValues["ComparisonValue"]);
        }
    }

    [Theory]
    [InlineData(null, "NotEmptyValidator")]
    [InlineData("", "NotEmptyValidator")]
    [InlineData(" \u2003\t", "NotEmptyValidator")]
    [InlineData("a@@b", "EmailValidator")]
    [InlineData("a@", "EmailValidator")]
    [InlineData("a@b", null)]
    [InlineData(" @ ", null)]
    [InlineData(" x y@b c ", null)]
    public async Task Password_recovery_stops_at_the_first_native_email_error(string? email, string? expectedCode)
    {
        var validator = new ForgotPasswordCommandValidator { RuleLevelCascadeMode = CascadeMode.Continue };
        var request = new ForgotPasswordCommand { Email = email! };
        var result = await validator.ValidateAsync(request, TestContext.Current.CancellationToken);
        Assert.Same(email, request.Email);
        if (expectedCode is null)
        {
            Assert.Empty(result.Errors);
            return;
        }

        var failure = Assert.Single(result.Errors);
        Assert.Equal("Email", failure.PropertyName);
        Assert.Equal(expectedCode, failure.ErrorCode);
        Assert.Equal(email, failure.AttemptedValue);
        Assert.Equal(Severity.Error, failure.Severity);
    }

    [Fact]
    public async Task A_canceled_validation_stops_before_any_rules_run()
    {
        var localizer = SharedResourcesLocalizerFactory.Create();
        var grants = new GetImpersonationGrantsQueryValidator(localizer);
        var recovery = new ForgotPasswordCommandValidator();
        var image = new UserImageValidator(localizer);
        var token = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await grants.ValidateAsync(new GetImpersonationGrantsQuery(Take: 501), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await recovery.ValidateAsync(new ForgotPasswordCommand(), token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await image.ValidateAsync(new FileUploadRequest(), token));
    }

    [Fact]
    public void Grant_and_upload_diagnostics_follow_the_current_language_of_each_call()
    {
        var localizer = SharedResourcesLocalizerFactory.Create();
        var grants = new GetImpersonationGrantsQueryValidator(localizer);
        var image = new UserImageValidator(localizer);
        var request = new FileUploadRequest { FileName = "avatar.WEBP", Data = [1] };
        var original = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var language in new[] { "en-US", "ar-OM", "en-US" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var arabic = language == "ar-OM";
                var upper = Assert.Single(grants.Validate(new GetImpersonationGrantsQuery(Take: 501)).Errors);
                Assert.Equal("Take", upper.PropertyName);
                Assert.Equal("LessThanOrEqualValidator", upper.ErrorCode);
                Assert.Equal(501, upper.AttemptedValue);
                Assert.Equal(500, upper.FormattedMessagePlaceholderValues["ComparisonValue"]);
                Assert.Equal(arabic ? "يجب أن تكون قيمة Take بين 1 و500." : "Take must be between 1 and 500.",
                    upper.ErrorMessage);

                var errors = image.Validate(request).Errors;
                Assert.Equal(new[] { "FileName", "Data" }, errors.Select(error => error.PropertyName));
                Assert.All(errors, error => Assert.Equal("PredicateValidator", error.ErrorCode));
                Assert.Equal(arabic ? "يُسمح فقط بالامتدادات .jpg, .jpeg, .png, .ico" :
                    "Only these extensions are allowed: .jpg, .jpeg, .png, .ico", errors[0].ErrorMessage);
                Assert.Equal(arabic ? "محتوى الملف لا يتطابق مع امتداده .WEBP." :
                    "File content does not match its .WEBP extension.", errors[1].ErrorMessage);
                Assert.Same(request, errors[1].AttemptedValue);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void File_policy_is_chosen_at_construction_and_messages_are_resolved_only_on_failure()
    {
        var localizer = SharedResourcesLocalizerFactory.Create();
        Assert.Throws<NotSupportedException>(() => new UserImageValidator(FileType.Document, localizer));
        Assert.Throws<NotSupportedException>(() => new UserImageValidator((FileType)99, localizer));
        var image = new UserImageValidator(null!);
        var upload = new FileUploadRequest { FileName = "image.JpEg", ContentType = "text/plain", Data = [255, 216, 255] };
        Assert.True(image.Validate(upload).IsValid);
        upload.FileName = "image.JPG";
        Assert.True(image.Validate(upload).IsValid);
        upload.FileName = "image.ICO";
        upload.Data = [0, 0, 1, 0];
        Assert.True(image.Validate(upload).IsValid);
        upload.Data.RemoveAt(3);
        Assert.Throws<NullReferenceException>(() => image.Validate(upload));
        var failure = Assert.Single(new UserImageValidator(localizer).Validate(upload).Errors);
        Assert.Equal("Data", failure.PropertyName);
        Assert.Equal("PredicateValidator", failure.ErrorCode);
        upload.FileName = "image.PdF";
        upload.Data = [.. "%PDF-"u8];
        var mismatch = Assert.Single(new UserImageValidator(localizer).Validate(upload).Errors);
        Assert.Equal("FileName", mismatch.PropertyName);
        Assert.True(new UserImageValidator(FileType.Pdf, localizer).Validate(upload).IsValid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public void Blank_file_names_accumulate_failures_without_a_header_error(string? name)
    {
        var validator = new UserImageValidator(SharedResourcesLocalizerFactory.Create());
        var upload = new FileUploadRequest { FileName = name!, Data = null! };
        var errors = validator.Validate(upload).Errors;
        Assert.Equal(new[] { "FileName", "FileName", "Data" }, errors.Select(e => e.PropertyName));
        Assert.Equal(new[] { "NotEmptyValidator", "PredicateValidator", "NotEmptyValidator" },
            errors.Select(e => e.ErrorCode));
        upload.Data = [1];
        Assert.Equal(new[] { "FileName", "FileName" }, validator.Validate(upload).Errors.Select(e => e.PropertyName));
        upload.FileName = "avatar.png";
        upload.Data.Clear();
        var empty = Assert.Single(validator.Validate(upload).Errors);
        Assert.Equal("Data", empty.PropertyName);
        Assert.Equal("NotEmptyValidator", empty.ErrorCode);
    }

    [Theory]
    [InlineData(FileType.Image, "avatar.PnG", 5)]
    [InlineData(FileType.Pdf, "pages.PDF", 10)]
    public void Upload_uses_an_inclusive_binary_megabyte_limit_and_still_checks_oversized_headers(
        FileType type, string name, int megabytes)
    {
        var validator = new UserImageValidator(type, SharedResourcesLocalizerFactory.Create());
        int limit = megabytes * 1024 * 1024;
        var bytes = new List<byte>(limit + 1);
        byte[] header = type == FileType.Image ? [137, 80, 78, 71, 13, 10, 26, 10] : [.. "%PDF-"u8];
        bytes.AddRange(header);
        bytes.AddRange(new byte[limit - header.Length]);
        var upload = new FileUploadRequest { FileName = name, Data = bytes };
        Assert.True(validator.Validate(upload).IsValid);
        bytes.Add(0);
        var failure = Assert.Single(validator.Validate(upload).Errors);
        Assert.Equal("Data", failure.PropertyName);
        Assert.Equal("PredicateValidator", failure.ErrorCode);
        Assert.Same(bytes, failure.AttemptedValue);
        Assert.Equal(type == FileType.Image ? "File must be <= 5 MB." : "File must be <= 10 MB.", failure.ErrorMessage);
        bytes[0] = 0;
        var errors = validator.Validate(upload).Errors;
        Assert.Equal(new[] { "Data", "Data" }, errors.Select(e => e.PropertyName));
        Assert.Same(bytes, errors[0].AttemptedValue);
        Assert.Same(upload, errors[1].AttemptedValue);
        Assert.Same(bytes, upload.Data);
        Assert.Equal(name, upload.FileName);
    }
}
