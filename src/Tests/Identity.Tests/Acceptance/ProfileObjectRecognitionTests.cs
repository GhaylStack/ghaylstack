using System.Net;
using System.Reflection;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Identity.Tests.Acceptance;

public sealed class ProfileObjectRecognitionTests
{
    private const string OldName = "1234567890abcdef1234567890abcdef_first.png";
    private const string ReplacementName = "ab00cd11ef22ab33cd44ef55ab66cd77_next.png";
    private const string External = "https://photos.example.test/Portrait-A.png?Tag=A%2BB";
    private const string Origin = "https://app.example.test:8443";
    private const string Phone = "+12025550121";
    private const string ChangedPhone = "+12025550122";
    private const string InitialStamp = "account-A.1";
    private const string SavedStamp = "account-A.2";

    // The stored name has a separate compatibility check. Do not derive the sample object
    // from the issuer or classifier whose behavior these tests exercise.
    private static string Folder => string.Concat(Assert.IsType<StoredNameAttribute>(
        typeof(GhaylUser).GetCustomAttribute<StoredNameAttribute>(inherit: false)).Name.Select(char.ToLowerInvariant));
    private static string Previous => $"uploads/{Folder}/{OldName}";
    private static string Next => $"uploads/{Folder}/{ReplacementName}";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [StoredName("Crest")]
    private abstract class CrestBadge;

    [StoredName("Badge-7 ق.ن")]
    private abstract class PunctuatedBadge;

    [Fact]
    public void Folder_normalization_substitutes_one_underscore_per_unsupported_character()
    {
        Assert.Equal("badge_7____", StorageUploadKeys.FolderFor<PunctuatedBadge>());
        var key = StorageUploadKeys.NewKey<PunctuatedBadge>("mark.png");
        Assert.StartsWith("uploads/badge_7____/", key, StringComparison.Ordinal);
        Assert.False(StorageUploadKeys.IsUploadOf<GhaylUser>(key));
    }

    [Fact]
    public void Issuance_preserves_safe_characters_and_separates_types_and_objects()
    {
        Assert.Equal(Folder, StorageUploadKeys.FolderFor<GhaylUser>());
        Assert.Equal("crest", StorageUploadKeys.FolderFor<CrestBadge>());
        Assert.NotEqual(Folder, StorageUploadKeys.FolderFor<CrestBadge>());
        Assert.Equal("uploads", StorageUploadKeys.UploadBasePath);
        Assert.Equal("public/", StorageVisibilityRoot.Public);
        Assert.Equal("private/", StorageVisibilityRoot.Private);
        const string input = "aZ_9.ب -/?B.png";
        const string sanitized = "aZ_9.__-__B.png";
        Assert.Equal(sanitized, StorageUploadKeys.SanitizeFileName(input));
        Assert.Throws<ArgumentNullException>(() => StorageUploadKeys.SanitizeFileName(null!));
        Assert.Throws<ArgumentException>(() => StorageUploadKeys.SanitizeFileName(""));
        Assert.Throws<ArgumentException>(() => StorageUploadKeys.SanitizeFileName(" \t"));
        var key = StorageUploadKeys.NewKey<GhaylUser>(input);
        Assert.NotEqual(key, StorageUploadKeys.NewKey<GhaylUser>(input));
        Assert.Collection(key.Split('/'),
            component => Assert.Equal("uploads", component),
            component => Assert.Equal(Folder, component),
            component => Assert.Matches("^[a-f0-9]{32}_aZ_9\\.__-__B\\.png$", component));
        Assert.True(StorageUploadKeys.IsUploadOf<GhaylUser>(key));
        Assert.False(StorageUploadKeys.IsUploadOf<CrestBadge>(key));
    }

    [Fact]
    public void An_issued_storage_reference_and_a_client_url_have_different_requirements()
    {
        Assert.True(StorageUploadKeys.IsUploadOf<GhaylUser>(Previous));
        Assert.False(ClientImageUrl.IsValid(Previous));
        Assert.True(StorageUploadKeys.IsUploadOf<GhaylUser>($"public/{Previous}"));
        foreach (var reference in new[] { $"/{Previous}", $"/public/{Previous}",
                     $"{Origin}/public/{Previous}?v=7", $"http://media.example.test/{Previous}?v=8" })
        {
            Assert.True(StorageUploadKeys.IsUploadOf<GhaylUser>(reference), reference);
            Assert.True(ClientImageUrl.IsValid(reference), reference);
        }

        Assert.True(ClientImageUrl.IsValid(External));
        Assert.False(StorageUploadKeys.IsUploadOf<GhaylUser>(External));
        Assert.False(StorageUploadKeys.IsUploadOf<CrestBadge>(Previous));
        Assert.True(ClientImageUrl.IsValid("/" + new string('a', 2047)));
        Assert.False(ClientImageUrl.IsValid("/" + new string('a', 2048)));
        foreach (var invalid in new[] { null, " ", "ftp://media.example.test/p.png", "//media.example.test/p.png" })
            Assert.False(ClientImageUrl.IsValid(invalid), invalid);
    }

    [Fact]
    public void Matching_a_filename_fragment_does_not_make_a_user_object()
    {
        foreach (var candidate in new[]
        {
            null, "", $"uploads/crest/{OldName}", $"uploads/{Folder.ToUpperInvariant()}/{OldName}",
            $"Uploads/{Folder}/{OldName}", $"uploads/{Folder}/{OldName[..32].ToUpperInvariant()}_first.png",
            $"uploads/{Folder}/{OldName[..32]}_", $"uploads/{Folder}/{OldName[1..]}",
            $"/../{Previous}", $"uploads\\{Folder}\\{OldName}", $"uploads/{Folder}%2F{OldName}",
            $"uploads/{Folder}%252F{OldName}", $"ftp://media.example.test/{Previous}"
        })
        {
            Assert.False(StorageUploadKeys.IsUploadOf<GhaylUser>(candidate), candidate);
        }
    }

    [Fact]
    public async Task Tenant_selection_controls_projection_count_and_both_writes()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        var other = profile.Store.OpenOtherTenant();
        await using var otherLifetime = other.ConfigureAwait(true);
        var foreign = Account("other", External);
        other.Users.Add(foreign);
        await other.SaveChangesAsync(Token);

        var selected = await profile.Service.GetAsync(profile.User.Id, Token);
        Assert.Equal($"{Origin}/{Previous}", selected.ImageUrl);
        Assert.NotNull(selected.ProfileVersion);
        Assert.NotEmpty(selected.ProfileVersion);
        Assert.DoesNotContain(selected.ProfileVersion, JsonSerializer.Serialize(selected), StringComparison.Ordinal);
        Assert.False(JsonSerializer.SerializeToElement(selected).TryGetProperty(nameof(selected.ProfileVersion), out _));
        Assert.Equal(1, await profile.Service.GetCountAsync(Token));
        Assert.Equal(selected.ImageUrl, Assert.Single(await profile.Service.GetListAsync(Token)).ImageUrl);

        foreach (var id in new[] { foreign.Id, "absent" })
        {
            await Missing(() => profile.Service.GetAsync(id, Token));
            await Missing(() => profile.Service.SetImageUrlAsync(id, null, Token));
            await Missing(() => profile.Update(Upload(), Token, delete: true, id: id));
        }

        Assert.Equal(External, (await other.Users.AsNoTracking().SingleAsync(x => x.Id == foreign.Id, Token)).ImageUrl?.OriginalString);
        Assert.Equal(Previous, (await profile.Read()).ImageUrl?.OriginalString);
        profile.AssertUntouched();

        static async Task Missing(Func<Task> operation) =>
            Check(await Assert.ThrowsAsync<NotFoundException>(operation).ConfigureAwait(true), HttpStatusCode.NotFound, "Identity.UserNotFound");
    }

    [Fact]
    public async Task Missing_tenant_is_rejected_before_mutation()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        var noSelection = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var service = profile.CreateService(noSelection);
        var failure = await Assert.ThrowsAsync<UnauthorizedException>(() => service.SetImageUrlAsync(profile.User.Id, null, Token));
        Check(failure, HttpStatusCode.Unauthorized, "Error.InvalidTenant", typeof(SharedResources));
        profile.AssertUntouched();
    }

    [Fact]
    public async Task A_managed_reference_can_be_kept_but_not_replaced_by_url()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        var current = $"/public/{Previous}";
        await profile.Seed(current);
        await profile.Service.SetImageUrlAsync(profile.User.Id, current, Token);
        Assert.Equal(current, (await profile.Read()).ImageUrl?.OriginalString);
        Assert.Empty(profile.Storage.ReceivedCalls());
    }

    [Fact]
    public async Task A_different_managed_url_or_malformed_value_cannot_bypass_an_upload()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(External);
        foreach (var candidate in new[] { $"/{Next}", $"/public/{Next}", $"{Origin}/images/edge/public/{Next}?v=7",
                     "local.png", "ftp://media.example.test/a.png", "//media.example.test/a.png" })
        {
            var failure = await Assert.ThrowsAsync<CustomException>(
                () => profile.Service.SetImageUrlAsync(profile.User.Id, candidate, Token));
            Check(failure, HttpStatusCode.BadRequest, "Identity.ProfileImageUrlNotAllowed");
        }

        Assert.Equal(External, (await profile.Read()).ImageUrl?.OriginalString);
        profile.AssertUntouched();
    }

    [Theory]
    [InlineData(External)]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Url_only_writes_refresh_the_session_and_never_touch_storage(string? supplied)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        var before = await profile.Version();
        await profile.Service.SetImageUrlAsync(profile.User.Id, supplied, Token);
        string? expected = string.IsNullOrWhiteSpace(supplied) ? null : supplied;
        Assert.Equal(expected, profile.WrittenUser?.ImageUrl?.OriginalString);
        Assert.Equal(expected, (await profile.Read()).ImageUrl?.OriginalString);
        var projected = await profile.Service.GetAsync(profile.User.Id, Token);
        Assert.Equal(expected, projected.ImageUrl);
        Assert.NotNull(projected.ProfileVersion);
        Assert.NotEqual(before, projected.ProfileVersion);
        Assert.Equal(["write", "refresh"], profile.Effects);
        Assert.Empty(profile.Storage.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_rejected_url_write_restores_the_uri_and_never_refreshes(bool conflict)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(External);
        profile.RejectWrite(conflict);
        var failure = await Assert.ThrowsAsync<CustomException>(
            () => profile.Service.SetImageUrlAsync(profile.User.Id, null, Token));
        CheckWriteFailure(failure, conflict, "Identity.UpdateProfileImageFailed");
        Assert.Equal(External, profile.WrittenUser?.ImageUrl?.OriginalString);
        Assert.Null(profile.SubmittedImage);
        Assert.Equal(External, (await profile.Read()).ImageUrl?.OriginalString);
        Assert.Equal(["write"], profile.Effects);
        Assert.Empty(profile.Storage.ReceivedCalls());
    }

    [Fact]
    public async Task An_inexact_version_fails_before_the_upload()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        var current = await profile.Version();
        var failure = await Assert.ThrowsAsync<CustomException>(() =>
            profile.Update(Upload(), Token, delete: true, versions: ["superseded", current + " "]));
        Check(failure, HttpStatusCode.PreconditionFailed, "Identity.ProfileChangedSinceLoaded");
        Assert.Equal(Previous, (await profile.Read()).ImageUrl?.OriginalString);
        profile.AssertUntouched();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_committed_new_upload_beats_delete_and_survives_cleanup_failure(bool cleanupFails)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        profile.FailCleanup = cleanupFails;
        var image = Upload();
        var before = await profile.Version();
        await profile.Update(image, Token, delete: true, versions: ["older", before]);

        var saved = await profile.Read();
        Assert.Equal("Second", saved.FirstName);
        Assert.Equal("Member", saved.LastName);
        Assert.Equal("ar", saved.Locale);
        Assert.Equal(Phone, saved.PhoneNumber);
        Assert.True(saved.PhoneNumberConfirmed);
        Assert.Equal(Next, saved.ImageUrl?.OriginalString);
        Assert.NotEqual(before, await profile.Version());
        await profile.AssertUpload(image, Token);
        Assert.Equal(2, profile.Storage.ReceivedCalls().Count());
        Assert.Equal(Previous, profile.RemovedPath);
        Assert.Equal(Next, profile.DurableAtRemoval);
        Assert.Equal(["upload", "write", "refresh", "remove"], profile.Effects);
    }

    [Fact]
    public async Task Deletion_with_a_new_phone_uses_the_stamp_write_and_clears_confirmation()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        await profile.Update(new FileUploadRequest(), Token, delete: true, phone: ChangedPhone);
        var saved = await profile.Read();
        Assert.Equal(ChangedPhone, saved.PhoneNumber);
        Assert.False(saved.PhoneNumberConfirmed);
        Assert.Null(saved.ImageUrl);
        Assert.Single(profile.Storage.ReceivedCalls());
        Assert.Equal(Previous, profile.RemovedPath);
        Assert.Null(profile.DurableAtRemoval);
        Assert.Equal(["stamp", "refresh", "remove"], profile.Effects);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deletion_leaves_shared_or_external_objects_alone(bool shared)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(shared ? Previous : External);
        if (shared)
        {
            profile.Store.Database.Users.Add(Account("peer", Previous));
            await profile.Store.Database.SaveChangesAsync(Token);
        }

        await profile.Update(new FileUploadRequest(), Token, delete: true);
        Assert.Null((await profile.Read()).ImageUrl);
        Assert.Equal(["write", "refresh"], profile.Effects);
        Assert.Empty(profile.Storage.ReceivedCalls());
        if (shared)
            Assert.Equal(Previous, (await profile.Read("peer")).ImageUrl?.OriginalString);
    }

    [Fact]
    public async Task Removing_an_avatar_cannot_remove_a_different_type_of_managed_object()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        var otherObject = $"uploads/crest/{OldName}";
        Assert.True(StorageUploadKeys.IsUploadOf<CrestBadge>(otherObject));
        await profile.Seed(otherObject);
        await profile.Update(new FileUploadRequest(), Token, delete: true);
        Assert.Null((await profile.Read()).ImageUrl);
        Assert.Empty(profile.Storage.ReceivedCalls());
        Assert.Equal(["write", "refresh"], profile.Effects);
    }

    [Fact]
    public async Task A_reissued_reference_remains_intact_after_a_successful_write()
    {
        var profile = new Profile { UploadResult = Previous };
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        var image = Upload();
        await profile.Update(image, Token, delete: true);
        await profile.AssertUpload(image, Token);
        Assert.Single(profile.Storage.ReceivedCalls());
        Assert.Equal(Previous, (await profile.Read()).ImageUrl?.OriginalString);
        Assert.Equal(["upload", "write", "refresh"], profile.Effects);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_write_restores_all_edited_fields_and_compensates_only_the_replacement(bool conflict)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        profile.RejectWrite(conflict);
        var image = Upload();
        var failure = await Assert.ThrowsAsync<CustomException>(() => profile.Update(image, Token, phone: ChangedPhone));
        CheckWriteFailure(failure, conflict, "Identity.UpdateProfileFailed");
        Assert.Equal(Next, profile.SubmittedImage);
        var attempted = Assert.IsType<GhaylUser>(profile.WrittenUser);
        foreach (var account in new[] { attempted, await profile.Read() })
        {
            Assert.Equal(Previous, account.ImageUrl?.OriginalString);
            Assert.Equal(Phone, account.PhoneNumber);
            Assert.True(account.PhoneNumberConfirmed);
            Assert.Equal("First", account.FirstName);
            Assert.Equal("Owner", account.LastName);
            Assert.Equal("en", account.Locale);
            Assert.Equal(InitialStamp, account.ConcurrencyStamp);
        }

        await profile.AssertUpload(image, Token);
        Assert.Equal(["upload", "stamp", "remove"], profile.Effects);
        Assert.Equal(Next, profile.RemovedPath);
        Assert.Equal(Previous, profile.DurableAtRemoval);
        Assert.Equal(CancellationToken.None, profile.RemovalToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Compensation_spares_the_original_and_any_other_referenced_replacement(bool original)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        profile.RejectWrite(false);
        profile.UploadResult = original ? Previous : Next;
        if (!original)
        {
            profile.Store.Database.Users.Add(Account("peer", Next));
            await profile.Store.Database.SaveChangesAsync(Token);
        }
        var failure = await Assert.ThrowsAsync<CustomException>(() => profile.Update(Upload(), Token));
        Check(failure, HttpStatusCode.BadRequest, "Identity.UpdateProfileFailed");
        Assert.Equal(["upload", "write"], profile.Effects);
        Assert.Single(profile.Storage.ReceivedCalls());
        Assert.Equal(Previous, (await profile.Read()).ImageUrl?.OriginalString);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("https://[")]
    public async Task No_write_or_cleanup_can_use_an_invalid_provider_reference(string reference)
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        profile.UploadResult = reference;
        var failure = await Assert.ThrowsAsync<CustomException>(() => profile.Update(Upload(), Token, delete: true));
        Check(failure, HttpStatusCode.BadRequest, "Identity.UpdateProfileImageFailed");
        Assert.Equal(["upload"], profile.Effects);
        Assert.Single(profile.Storage.ReceivedCalls());
        Assert.Equal(Previous, (await profile.Read()).ImageUrl?.OriginalString);
    }

    [Fact]
    public async Task Cancellation_after_upload_propagates_and_leaves_the_old_object_in_place()
    {
        var profile = new Profile();
        await using var lifetime = profile.ConfigureAwait(true);
        await profile.Seed(Previous);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        profile.OnUpload = request.Cancel;
        var image = Upload();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => profile.Update(image, request.Token));
        await profile.AssertUpload(image, request.Token);
        Assert.Equal(["upload", "remove"], profile.Effects);
        Assert.Equal(Next, profile.RemovedPath);
        Assert.Equal(CancellationToken.None, profile.RemovalToken);
        Assert.Equal(Previous, (await profile.Read()).ImageUrl?.OriginalString);
    }

    private static FileUploadRequest Upload() => new()
    {
        FileName = "next.png", ContentType = "image/png", Data = [137, 80, 78, 71, 13, 10, 26, 10]
    };

    private static GhaylUser Account(string id, string reference) => new()
    {
        Id = id, UserName = id, NormalizedUserName = id.ToUpperInvariant(),
        FirstName = "First", LastName = "Owner", Locale = "en",
        PhoneNumber = Phone, PhoneNumberConfirmed = true, ConcurrencyStamp = InitialStamp,
        ImageUrl = new Uri(reference, UriKind.RelativeOrAbsolute)
    };

    private static void CheckWriteFailure(CustomException error, bool conflict, string ordinaryKey) =>
        Check(error, conflict ? HttpStatusCode.PreconditionFailed : HttpStatusCode.BadRequest,
            conflict ? "Identity.ProfileChangedSinceLoaded" : ordinaryKey);

    private static void Check(CustomException error, HttpStatusCode status, string key, Type? resources = null)
    {
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(resources ?? typeof(IdentityResources), error.ResourceSource);
    }

    // SQLite supplies the queries and durable state. Only the Identity and storage
    // boundaries are substituted. Record the last committed reference at removal time.
    private sealed class Profile : IAsyncDisposable
    {
        private readonly IdentityErrorDescriber errors = new();
        private readonly UserManager<GhaylUser> manager;
        private readonly SignInManager<GhaylUser> signIn;
        private IdentityResult result = IdentityResult.Success;

        public ScopedAccountStore Store { get; } = new("selected");
        public IStorageService Storage { get; } = Substitute.For<IStorageService>();
        public IUserProfileService Service { get; }
        public GhaylUser User { get; private set; } = null!;
        public List<string> Effects { get; } = [];
        public string UploadResult { get; set; } = Next;
        public Action? OnUpload { get; set; }
        public bool FailCleanup { get; set; }
        public GhaylUser? WrittenUser { get; private set; }
        public string? SubmittedImage { get; private set; }
        public string? RemovedPath { get; private set; }
        public string? DurableAtRemoval { get; private set; }
        public CancellationToken RemovalToken { get; private set; }

        public Profile()
        {
            var options = Options.Create(new IdentityOptions());
            manager = Substitute.For<UserManager<GhaylUser>>(
                Substitute.For<IUserStore<GhaylUser>>(), options, new PasswordHasher<GhaylUser>(),
                Array.Empty<IUserValidator<GhaylUser>>(), Array.Empty<IPasswordValidator<GhaylUser>>(),
                new UpperInvariantLookupNormalizer(), errors, Substitute.For<IServiceProvider>(),
                NullLogger<UserManager<GhaylUser>>.Instance);
            signIn = Substitute.For<SignInManager<GhaylUser>>(
                manager, Substitute.For<IHttpContextAccessor>(), Substitute.For<IUserClaimsPrincipalFactory<GhaylUser>>(),
                options, NullLogger<SignInManager<GhaylUser>>.Instance, Substitute.For<IAuthenticationSchemeProvider>(),
                Substitute.For<IUserConfirmation<GhaylUser>>());
            Service = Assert.IsAssignableFrom<IUserProfileService>(CreateService(Store.Selection));
        }

        public UserProfileService CreateService(IMultiTenantContextAccessor<AppTenantInfo> selection)
        {
            var request = Substitute.For<IRequestContextService>();
            request.Origin.Returns(Origin);
            return new UserProfileService(manager, signIn, Storage, selection, request, errors);
        }

        public async Task Seed(string reference)
        {
            await Store.InitializeAsync().ConfigureAwait(true);
            User = Account("selected-owner", reference);
            await Store.BindAsync(manager, User).ConfigureAwait(true);
            manager.SupportsUserSecurityStamp.Returns(true);
            manager.UpdateAsync(Arg.Any<GhaylUser>()).Returns(call => Write("write", call.Arg<GhaylUser>()));
            manager.UpdateSecurityStampAsync(Arg.Any<GhaylUser>()).Returns(call => Write("stamp", call.Arg<GhaylUser>()));
            signIn.RefreshSignInAsync(Arg.Any<GhaylUser>()).Returns(call =>
            {
                Assert.Same(WrittenUser, call.Arg<GhaylUser>());
                Effects.Add("refresh");
                return Task.CompletedTask;
            });
            Storage.UploadAsync<GhaylUser>(Arg.Any<FileUploadRequest>(), Arg.Any<FileType>(), Arg.Any<CancellationToken>())
                .Returns(_ =>
                {
                    Effects.Add("upload");
                    OnUpload?.Invoke();
                    return Task.FromResult(UploadResult);
                });
            Storage.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Remove(call.Arg<string>(), call.Arg<CancellationToken>()));
            Storage.ClearReceivedCalls();
        }

        public Task Update(FileUploadRequest image, CancellationToken cancellation, bool delete = false, string phone = Phone,
            IReadOnlyList<string>? versions = null, string? id = null) =>
            Service.UpdateAsync(id ?? User.Id, "Second", "Member", phone, image, delete, "ar", versions, cancellation);

        public async Task<string> Version() =>
            Assert.IsType<string>((await Service.GetAsync(User.Id, Token).ConfigureAwait(true)).ProfileVersion);

        public Task<GhaylUser> Read(string? id = null) =>
            Store.Database.Users.AsNoTracking().SingleAsync(x => x.Id == (id ?? User.Id), Token);

        public void RejectWrite(bool conflict) =>
            result = IdentityResult.Failed(conflict ? errors.ConcurrencyFailure() : new IdentityError { Code = "Rejected" });

        private async Task<IdentityResult> Write(string operation, GhaylUser user)
        {
            Effects.Add(operation);
            WrittenUser = user;
            SubmittedImage = user.ImageUrl?.OriginalString;
            Assert.Equal(User.Id, user.Id);
            if (result.Succeeded)
            {
                user.ConcurrencyStamp = SavedStamp;
                await Store.Database.SaveChangesAsync(Token).ConfigureAwait(true);
            }
            return result;
        }

        private async Task Remove(string path, CancellationToken token)
        {
            Effects.Add("remove");
            RemovedPath = path;
            RemovalToken = token;
            DurableAtRemoval = (await Read().ConfigureAwait(true)).ImageUrl?.OriginalString;
            if (FailCleanup)
                throw new IOException("Synthetic cleanup failure");
        }

        public void AssertUntouched()
        {
            Assert.Empty(Effects);
            Assert.Empty(Storage.ReceivedCalls());
        }

        public async Task AssertUpload(FileUploadRequest image, CancellationToken cancellation) =>
            await Storage.Received(1).UploadAsync<GhaylUser>(
                Arg.Is<FileUploadRequest>(value => ReferenceEquals(value, image)), FileType.Image, cancellation).ConfigureAwait(true);

        public ValueTask DisposeAsync()
        {
            manager.Dispose();
            return Store.DisposeAsync();
        }
    }
}
