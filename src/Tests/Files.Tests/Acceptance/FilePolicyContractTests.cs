using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace GhaylStack.Modules.Files.Tests.Acceptance;

public sealed class FilePolicyContractTests
{
    [Fact]
    public void Null_collection_and_entry_report_different_parameters()
    {
        Assert.Throws<ArgumentNullException>("policies", () => new FileAccessPolicyRegistry(null!));
        Assert.Throws<ArgumentNullException>("policy", () => new FileAccessPolicyRegistry([Policy("case"), null!]));
    }

    [Fact]
    public void Null_names_report_whether_the_error_originated_in_registration_or_lookup()
    {
        Assert.Throws<ArgumentNullException>("owner", () => new FileAccessPolicyRegistry([Policy(null!)]));
        var registry = new FileAccessPolicyRegistry([]);
        Assert.Throws<ArgumentNullException>("ownerType", () => registry.Resolve(null!));
        Assert.Null(registry.ForGenericListing(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    [InlineData("\u2003")]
    public void Blank_names_fail_at_the_matching_boundary(string owner)
    {
        Assert.Throws<ArgumentException>(nameof(owner), () => new FileAccessPolicyRegistry([Policy(owner)]));
        var registry = new FileAccessPolicyRegistry([]);
        Assert.Throws<ArgumentException>("ownerType", () => registry.Resolve(owner));
        Assert.Null(registry.ForGenericListing(owner));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void Duplicate_registration_retains_the_winning_instance(bool firstPrivate, bool lastPrivate, bool keepFirst)
    {
        var first = Policy("FoLdEr", firstPrivate);
        var last = Policy("folder", lastPrivate);
        var registry = new FileAccessPolicyRegistry([first, last]);
        Assert.Same(keepFirst ? first : last, registry.Resolve("FOLDER"));
        if (firstPrivate || lastPrivate)
        {
            Assert.Null(registry.ForGenericListing("Folder"));
            Assert.Equal(keepFirst ? "FoLdEr" : "folder", Assert.Single(registry.GetPrivateOwners()));
        }
        else
        {
            Assert.Same(last, registry.ForGenericListing("Folder"));
            Assert.Empty(registry.GetPrivateOwners());
        }
    }

    [Fact]
    public void Each_scope_has_a_distinct_index_and_preserves_whitespace()
    {
        var padded = Policy(" Case ", true);
        var ordinary = Policy("case");
        var registry = new FileAccessPolicyRegistry([padded, ordinary]);
        Assert.Same(padded, registry.Resolve(" cASE "));
        Assert.Same(ordinary, registry.Resolve("CASE"));
        Assert.Null(registry.Resolve(" Case"));
        Assert.Null(registry.Resolve("case "));
        Assert.Null(registry.ForGenericListing("absent"));
        Assert.Null(new FileAccessPolicyRegistry([]).Resolve("case"));
        Assert.Same(ordinary, registry.Resolve("case"));
    }

    [Fact]
    public void Registration_consumes_the_stream_once_and_never_downgrades_a_private_winner()
    {
        var passes = 0;
        var winner = Policy("Report", true);
        IEnumerable<IFileAccessPolicy> Stream()
        {
            passes++;
            yield return Policy("REPORT", true);
            yield return Policy("report");
            yield return winner;
            yield return Policy("RePoRt");
        }

        var registry = new FileAccessPolicyRegistry(Stream());
        Assert.Equal(1, passes);
        Assert.Same(winner, registry.Resolve("report"));
        Assert.Same(winner, registry.Resolve("REPORT"));
        Assert.Equal(1, passes);
    }

    [Fact]
    public void Registration_stops_at_the_first_invalid_entry_and_propagates_enumerator_failures()
    {
        var failure = new InvalidOperationException("Registration source failed");
        IEnumerable<IFileAccessPolicy> Stream(IFileAccessPolicy entry)
        {
            yield return entry;
            throw failure;
        }

        Assert.Throws<ArgumentException>("owner", () => new FileAccessPolicyRegistry(Stream(Policy(" "))));
        var thrown = Assert.Throws<InvalidOperationException>(() => new FileAccessPolicyRegistry(Stream(Policy("ok"))));
        Assert.Same(failure, thrown);
    }

    [Fact]
    public void Getter_failures_propagate_to_the_registrant()
    {
        var ownerFailure = new InvalidOperationException("Missing owner");
        var broken = new RecordingPolicy(() => throw ownerFailure, () => false);
        Assert.Same(ownerFailure, Assert.Throws<InvalidOperationException>(() => new FileAccessPolicyRegistry([broken])));

        var privacyFailure = new InvalidOperationException("Privacy unavailable");
        var duplicate = new RecordingPolicy(() => "case", () => throw privacyFailure);
        Assert.Same(privacyFailure, Assert.Throws<InvalidOperationException>(
            () => new FileAccessPolicyRegistry([Policy("CASE", true), duplicate])));
    }

    [Fact]
    public void Private_owner_snapshots_follow_first_key_order_but_use_winning_names()
    {
        var registry = new FileAccessPolicyRegistry([
            Policy("zulu"), Policy("ALPHA", true), Policy("public"),
            Policy("Zulu", true), Policy("alpha", true), Policy("ZULU"), Policy("Mid", true),
        ]);
        string[] expected = ["Zulu", "alpha", "Mid"];
        var first = registry.GetPrivateOwners();
        Assert.Equal(expected, first);
        first[1] = "tampered";
        Assert.Equal(expected, registry.GetPrivateOwners());
        Assert.Null(registry.ForGenericListing("ALPHA"));
    }

    [Fact]
    public void Listing_and_resolution_do_not_dispatch_authorization_decisions()
    {
        var policy = Policy("entry");
        var registry = new FileAccessPolicyRegistry([policy]);
        Assert.Same(policy, registry.Resolve("ENTRY"));
        Assert.Same(policy, registry.ForGenericListing("Entry"));
        Assert.Empty(registry.GetPrivateOwners());
        Assert.Equal(0, policy.AttachCalls);
        Assert.Equal(0, policy.ReadCalls);
        Assert.Equal(0, policy.DeleteCalls);
        Assert.Equal(0, policy.ChangeVisibilityCalls);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "/resources/a%20b?download=1")]
    public void Description_preserves_public_and_private_metadata(bool privateFile, string? url)
    {
        Guid? ownerId = privateFile ? Guid.NewGuid() : null;
        var visibility = privateFile ? Visibility.Private : Visibility.Public;
        var file = Asset(Key, ownerId: ownerId, visibility: visibility);
        file.MarkAvailable(3_500_000_001L, ScanStatus.Clean);
        var dto = FileListing.Describe(file, url);
        Assert.Equal(AssetId, dto.Id);
        Assert.Equal("Ticket", dto.OwnerType);
        Assert.Equal(ownerId, dto.OwnerId);
        Assert.Equal("مرفق الطلب.pdf", dto.OriginalFileName);
        Assert.Equal("application/pdf", dto.ContentType);
        Assert.Equal(3_500_000_001L, dto.SizeBytes);
        Assert.Equal(visibility, dto.Visibility);
        Assert.Equal(FileAssetStatus.Available, dto.Status);
        Assert.Equal(1, dto.ScanStatus);
        Assert.Equal(file.CreatedAtUtc, dto.CreatedAtUtc);
        Assert.Equal(url, dto.PublicUrl);
        Assert.Equal("uploader", dto.CreatedByUserId);
        Assert.Null(dto.DeletedOnUtc);
        Assert.Null(dto.DeletedBy);
    }

    [Fact]
    public void Pending_file_description_has_no_implicit_url_or_status_filter()
    {
        var dto = FileListing.Describe(Asset(Key));
        Assert.Null(dto.PublicUrl);
        Assert.Equal(FileAssetStatus.PendingUpload, dto.Status);
        Assert.Equal(0, dto.ScanStatus);
        Assert.Throws<NullReferenceException>(() => FileListing.Describe(null!));
    }

    [Theory]
    [InlineData(ScanStatus.Infected, 2)]
    [InlineData(ScanStatus.ScanFailed, 3)]
    public void Trash_description_preserves_persisted_deletion_and_scan_values(ScanStatus scan, int code)
    {
        using var records = new StoredAssets();
        var file = Asset(Key);
        var entry = records.Entry(file);
        var removed = new DateTimeOffset(2027, 6, 12, 15, 4, 2, TimeSpan.Zero);
        entry.Property(row => row.IsDeleted).CurrentValue = true;
        entry.Property(row => row.DeletedOnUtc).CurrentValue = removed;
        entry.Property(row => row.DeletedBy).CurrentValue = "operator";
        entry.Property(row => row.ScanStatus).CurrentValue = scan;
        var dto = FileListing.Describe(file);
        Assert.Equal(removed, dto.DeletedOnUtc);
        Assert.Equal("operator", dto.DeletedBy);
        Assert.Equal("uploader", dto.CreatedByUserId);
        Assert.Equal(code, dto.ScanStatus);
        Assert.Null(dto.PublicUrl);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Matching_uses_the_stored_month_and_sanitized_name_independently_of_visibility(bool rooted)
    {
        var key = rooted ? Key : Key["public/".Length..];
        var file = Asset(key, visibility: Visibility.Private);
        Assert.True(FileListing.MatchesPublicKey(file, "alpha", rooted));
        Assert.False(FileListing.MatchesPublicKey(file, "alpha", !rooted));
        Assert.False(FileListing.MatchesPublicKey(file, "Alpha", rooted));
        Assert.False(FileListing.MatchesPublicKey(file, "beta", rooted));
        var sanitized = Asset(key.Replace("file.pdf", "a___b.pdf", StringComparison.Ordinal), "a +بb.pdf");
        Assert.True(FileListing.MatchesPublicKey(sanitized, "alpha", rooted));
    }

    [Theory]
    [InlineData("tenants/", "tenant/")]
    [InlineData("ticket", "Ticket")]
    [InlineData("ticket", "invoices")]
    [InlineData("ticket/", "ticket//")]
    [InlineData("ticket/", "ticket")]
    [InlineData("2001", "0000")]
    [InlineData("2001", "001")]
    [InlineData("2001", " 2001")]
    [InlineData("/02/", "/00/")]
    [InlineData("/02/", "/13/")]
    [InlineData("/02/", "/2/")]
    [InlineData("/02/", "//")]
    [InlineData("eeff/", "ee00/")]
    [InlineData("eeff/", "EEFF/")]
    [InlineData("file.pdf", "File.pdf")]
    [InlineData("file.pdf", "file.pdf/")]
    [InlineData("file.pdf", "f\\ile.pdf")]
    [InlineData("file.pdf", "file.pdf?")]
    [InlineData("file.pdf", "file.pdf#")]
    [InlineData("file.pdf", "%66ile.pdf")]
    [InlineData("file.pdf", "file\t.pdf")]
    public void Noncanonical_storage_keys_are_denied_in_both_layouts(string segment, string replacement)
    {
        var mutated = Key.Replace(segment, replacement, StringComparison.Ordinal);
        Assert.NotEqual(Key, mutated);
        Assert.False(FileListing.MatchesPublicKey(Asset(mutated), "alpha", true));
        Assert.False(FileListing.MatchesPublicKey(Asset(mutated["public/".Length..]), "alpha", false));
    }

    [Fact]
    public void Visibility_root_is_ordinal()
    {
        Assert.False(FileListing.MatchesPublicKey(Asset("Public/" + Key["public/".Length..]), "alpha", true));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    public void Dot_names_are_denied_even_when_the_last_segment_matches(string name)
    {
        var key = Key.Replace("file.pdf", name, StringComparison.Ordinal);
        Assert.False(FileListing.MatchesPublicKey(Asset(key, name), "alpha", true));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Missing_storage_names_and_keys_are_rejected(string blank)
    {
        ArgumentNullException.ThrowIfNull(blank);
        using var records = new StoredAssets();
        var missingKey = Asset(Key);
        records.Entry(missingKey).Property(row => row.StorageKey).CurrentValue = blank;
        Assert.False(FileListing.MatchesPublicKey(missingKey, "alpha", true));
        var key = Key.Replace("file.pdf", blank.Replace(' ', '_'), StringComparison.Ordinal);
        var missingName = Asset(key);
        records.Entry(missingName).Property(row => row.FileName).CurrentValue = blank;
        Assert.False(FileListing.MatchesPublicKey(missingName, "alpha", true));
    }

    [Fact]
    public void Invalid_tenant_reaching_the_builder_preserves_its_argument_error()
    {
        var file = Asset(Key);
        var expected = Assert.ThrowsAny<ArgumentException>(() => StorageKeyBuilder.Build(
            " ", file.OwnerType, file.Id, file.FileName, DateTimeOffset.UtcNow, Visibility.Public));
        var actual = Assert.ThrowsAny<ArgumentException>(() => FileListing.MatchesPublicKey(file, " ", true));
        Assert.Equal(expected.GetType(), actual.GetType());
        Assert.Equal(expected.ParamName, actual.ParamName);
    }

    private static RecordingPolicy Policy(string owner, bool requiresPrivateFiles = false)
        => new(() => owner, () => requiresPrivateFiles);

    private sealed class RecordingPolicy(Func<string> owner, Func<bool> requiresPrivateFiles) : IFileAccessPolicy
    {
        public string OwnerType => owner();
        public bool RequiresPrivateFiles => requiresPrivateFiles();

        public int AttachCalls { get; private set; }
        public int ReadCalls { get; private set; }
        public int DeleteCalls { get; private set; }
        public int ChangeVisibilityCalls { get; private set; }

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken)
        {
            AttachCalls++;
            return Task.FromResult(false);
        }

        public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
        {
            ReadCalls++;
            return Task.FromResult(false);
        }

        public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
        {
            DeleteCalls++;
            return Task.FromResult(false);
        }

        public Task<bool> CanChangeVisibilityAsync(
            FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
        {
            ChangeVisibilityCalls++;
            return Task.FromResult(false);
        }
    }

    private const string Key = "public/tenants/alpha/ticket/2001/02/00112233445566778899aabbccddeeff/file.pdf";
    private static readonly Guid AssetId = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

    private static FileAsset Asset(
        string key, string name = "file.pdf", Guid? ownerId = null, Visibility visibility = Visibility.Public)
        => FileAsset.CreatePending(
            AssetId, "Ticket", ownerId, "مرفق الطلب.pdf", name, "application/pdf", 3_500_000_001L,
            key, visibility, "uploader", DateTimeOffset.UtcNow.AddHours(1));

    // Use EF's public entry API for persisted states that upload creation cannot represent.
    // The entries stay detached. No database is opened or written.
    private sealed class StoredAssets : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseNpgsql();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<FileAsset>().HasKey(row => row.Id);
    }
}
