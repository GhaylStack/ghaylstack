using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.v1.Users.RegisterUser;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Features.v1.Users.RegisterUser;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;
using Annotations = System.ComponentModel.DataAnnotations;

namespace Identity.Tests.Acceptance;

public sealed class IdentityPolicyContractTests(ITestOutputHelper output)
{
    private const string GrantIndex = "IX_RoleClaims_RoleId_ClaimType_ClaimValue";
    private const string ClaimLogFormat =
        "Another writer supplied role claims for {Role} in tenant {Tenant}. Checking the remaining permissions.";

    [Fact]
    public void Grant_index_identifier_is_a_compile_time_constant()
    {
        const string identifier = RoleClaimUniqueness.IndexName;
        Assert.Equal(GrantIndex, identifier);
    }

    [Fact]
    public void Offline_model_keeps_grant_uniqueness_separate_from_required_tenant_ownership()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMultiTenant<AppTenantInfo>();
        using var provider = services.BuildServiceProvider();
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql().Options;
        using var database = new IdentityDbContext(accessor, options, Options.Create(new DatabaseOptions()), new EnvironmentStub());
        var table = Assert.Single(database.Model.GetEntityTypes(),
            type => type.GetSchema() == "identity" && type.GetTableName() == "RoleClaims");
        var index = Assert.Single(table.GetIndexes(), item => item.GetDatabaseName() == GrantIndex);
        Assert.True(index.IsUnique);
        Assert.Equal(["RoleId", "ClaimType", "ClaimValue"], index.Properties.Select(property => property.Name));
        Assert.False(Assert.Single(table.GetProperties(), property => property.Name == "TenantId").IsNullable);
        Assert.True(Assert.Single(table.GetProperties(), property => property.Name == "ClaimType").IsNullable);
        Assert.True(Assert.Single(table.GetProperties(), property => property.Name == "ClaimValue").IsNullable);
    }

    private sealed class EnvironmentStub : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "Identity.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Theory]
    [InlineData("23505", GrantIndex, true)]
    [InlineData("23505", null, false)]
    [InlineData("23505", "", false)]
    [InlineData("23505", "IX_RoleClaims_RoleId", false)]
    [InlineData("23505", "PK_RoleClaims", false)]
    [InlineData("23505", "IX_UserClaims_UserId_ClaimType_ClaimValue", false)]
    [InlineData("23505", "ix_RoleClaims_RoleId_ClaimType_ClaimValue", false)]
    [InlineData("23505", " " + GrantIndex, false)]
    [InlineData("23505", GrantIndex + " ", false)]
    [InlineData("23505", "identity." + GrantIndex, false)]
    [InlineData("23505", "copy_" + GrantIndex, false)]
    [InlineData("23505", GrantIndex + "_copy", false)]
    [InlineData("23503", GrantIndex, false)]
    [InlineData("23502", GrantIndex, false)]
    [InlineData("40001", GrantIndex, false)]
    public void Conflict_requires_exact_constraint_and_state(string state, string? constraint, bool expected)
    {
        var cause = new PostgresException("Unrelated text", "ERROR", "ERROR", state,
            schemaName: "different", tableName: "OtherTable", constraintName: constraint);
        var error = new DbUpdateException("Write failed", cause);
        Assert.Equal(expected, RoleClaimUniqueness.IsDuplicateRoleClaim(exception: error));
    }

    [Fact]
    public void Only_an_immediate_provider_error_counts_even_when_messages_imitate_it()
    {
        const string imitation = "23505 unique violation on " + GrantIndex;
        var match = new PostgresException("No details", "ERROR", "ERROR",
            PostgresErrorCodes.UniqueViolation, constraintName: GrantIndex);
        Assert.True(RoleClaimUniqueness.IsDuplicateRoleClaim(new DbUpdateException("Unknown", match)));
        Assert.False(RoleClaimUniqueness.IsDuplicateRoleClaim(new DbUpdateException(imitation)));
        Exception[] others =
        [
            new InvalidOperationException(imitation),
            new SqliteException(imitation, 19, 2067),
            new NpgsqlException(imitation),
            new NpgsqlException(imitation, match),
            new InvalidOperationException(imitation, match),
            new AggregateException(match),
            new DbUpdateException(imitation, match),
            new PostgresException(imitation, "ERROR", "ERROR", "23505", constraintName: "Other")
        ];
        foreach (var cause in others)
        {
            Assert.False(RoleClaimUniqueness.IsDuplicateRoleClaim(new DbUpdateException(imitation, cause)),
                $"Unexpected direct cause accepted: {cause.GetType().Name}");
        }
    }

    [Theory]
    [InlineData("Reviewer", "Acme")]
    [InlineData("", "Globex")]
    [InlineData("Reporter", "")]
    [InlineData(null, "Acme")]
    [InlineData("Reviewer", null)]
    [InlineData(null, null)]
    public void Recovery_event_preserves_structured_fields_and_respects_log_level(string? role, string? tenant)
    {
        var logger = new CaptureLogger(LogLevel.Information);
        logger.LogRoleClaimsAlreadyInserted(role: role, tenant: tenant);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal(2, entry.Id.Id);
        Assert.Equal("LogRoleClaimsAlreadyInserted", entry.Id.Name);
        Assert.Null(entry.Exception);
        var fields = entry.Fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        Assert.Equal(3, fields.Count);
        Assert.Equal(role, fields["Role"]);
        Assert.Equal(tenant, fields["Tenant"]);
        Assert.Equal(ClaimLogFormat, fields["{OriginalFormat}"]);
        if (role is not null && tenant is not null)
        {
            Assert.Equal($"Another writer supplied role claims for {role} in tenant {tenant}. Checking the remaining permissions.",
                entry.Text);
        }

        var quiet = new CaptureLogger(LogLevel.Warning);
        quiet.LogRoleClaimsAlreadyInserted(role, tenant);
        Assert.Empty(quiet.Entries);
    }

    private sealed record Entry(LogLevel Level, EventId Id, Exception? Exception,
        KeyValuePair<string, object?>[] Fields, string Text);

    private sealed class CaptureLogger(LogLevel minimum) : ILogger
    {
        public List<Entry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimum;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(state);
            Entries.Add(new Entry(logLevel, eventId, exception, fields.ToArray(), formatter(state, exception)));
        }
    }

    private sealed record Diagnostic(string Member, string Message);
    private static readonly Diagnostic KeyRequired = new("SigningKey", "No Key defined in JwtOptions config");
    private static readonly Diagnostic KeyShort = new("SigningKey", "SigningKey must be at least 32 characters long.");
    private static readonly Diagnostic SampleKey = new("SigningKey",
        "SigningKey looks like a sample placeholder ('replace-with-…'). Set a real secret via environment variable or user-secrets before starting the host.");
    private static readonly Diagnostic IssuerRequired = new("Issuer", "No Issuer defined in JwtOptions config");
    private static readonly Diagnostic AudienceRequired = new("Audience", "No Audience defined in JwtOptions config");

    [Theory]
    [InlineData("en")]
    [InlineData("ar-OM")]
    public void Missing_and_sample_settings_produce_ordered_English_diagnostics(string culture)
    {
        using var scope = new UiCulture(culture);
        var defaults = new JwtOptions();
        Assert.Equal(string.Empty, defaults.Issuer);
        Assert.Equal(string.Empty, defaults.Audience);
        CheckValue(string.Empty, defaults.SigningKey, "SigningKey");
        Assert.Equal(30, defaults.AccessTokenMinutes);
        Assert.Equal(7, defaults.RefreshTokenDays);
        CheckSettings(defaults, KeyRequired, IssuerRequired, AudienceRequired);
        CheckSettings(Settings(null, null, null), KeyRequired, IssuerRequired, AudienceRequired);
        CheckSettings(Settings(null), KeyRequired);
        CheckSettings(Settings(string.Empty), KeyRequired);
        var material = new string('s', 32);
        CheckSettings(Settings(material, null), IssuerRequired);
        CheckSettings(Settings(material, string.Empty), IssuerRequired);
        CheckSettings(Settings(material, audience: null), AudienceRequired);
        CheckSettings(Settings(material, audience: string.Empty), AudienceRequired);
        CheckSettings(Settings("replace-with", "", ""), KeyShort, SampleKey, IssuerRequired, AudienceRequired);
        CheckSettings(Settings("RePlAcE-WiTh"), KeyShort, SampleKey);
        CheckSettings(Settings(material + "REPLACE-WITH"), SampleKey);
        CheckSettings(Settings("replace-with" + material), SampleKey);
        CheckSettings(Settings("xRePlaCe-WiTh" + material + "replace-with"), SampleKey);
        CheckSettings(Settings(material + "replace with"));
        CheckSettings(Settings(material + "replace_with"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(256)]
    public void Key_length_counts_original_UTF16_units(int units)
    {
        Diagnostic[] expected = units < 32 ? [KeyShort] : [];
        CheckSettings(Settings(new string('x', units)), expected);
        CheckSettings(Settings(new string(' ', units), " ", " "), expected);
    }

    [Fact]
    public void Multibyte_keys_and_surrogate_pairs_follow_the_same_boundary()
    {
        CheckSettings(Settings(new string('\u0645', 20)), KeyShort);
        CheckSettings(Settings(new string('x', 29) + "\U0001F30D"), KeyShort);
        CheckSettings(Settings(new string('x', 30) + "\U0001F30D"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, -1)]
    [InlineData(int.MinValue, int.MaxValue)]
    [InlineData(int.MaxValue, int.MinValue)]
    public void Direct_validation_preserves_unbounded_lifetimes_and_non_URI_fields(int minutes, int days)
    {
        CheckSettings(new JwtOptions
        {
            Issuer = " issuer text ",
            Audience = " audience text ",
            SigningKey = new string('x', 32),
            AccessTokenMinutes = minutes,
            RefreshTokenDays = days
        });
    }

    private static JwtOptions Settings(string? key, string? issuer = "issuer", string? audience = "audience") =>
        new()
        {
            // Missing values can enter the options object at runtime.
            SigningKey = key!,
            Issuer = issuer!,
            Audience = audience!
        };

    private static void CheckSettings(JwtOptions options, params Diagnostic[] expected)
    {
        var before = (options.SigningKey, options.Issuer, options.Audience, options.AccessTokenMinutes, options.RefreshTokenDays);
        var context = new Annotations.ValidationContext(options);
        var results = options.Validate(validationContext: context);
        CheckDiagnostics(results, expected);
        CheckDiagnostics(results, expected);
        var fromAnnotations = new List<Annotations.ValidationResult>();
        Assert.Equal(expected.Length == 0,
            Annotations.Validator.TryValidateObject(options, context, fromAnnotations, validateAllProperties: true));
        CheckDiagnostics(fromAnnotations, expected);
        CheckValue(before.SigningKey, options.SigningKey, "SigningKey");
        Assert.Equal(before.Issuer, options.Issuer);
        Assert.Equal(before.Audience, options.Audience);
        Assert.Equal(before.AccessTokenMinutes, options.AccessTokenMinutes);
        Assert.Equal(before.RefreshTokenDays, options.RefreshTokenDays);
    }

    private static void CheckDiagnostics(IEnumerable<Annotations.ValidationResult> results, Diagnostic[] expected)
    {
        var errors = results.ToArray();
        Assert.Equal(expected.Length, errors.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].Member, Assert.Single(errors[i].MemberNames));
            CheckValue(expected[i].Message, errors[i].ErrorMessage, $"Diagnostic {i + 1}");
        }
    }

    // Avoid putting supplied signing material or attempted passwords in test output, even on failure.
    private static void CheckValue(object? expected, object? actual, string label) =>
        Assert.True(Equals(expected, actual), $"{label} differed from its expected value.");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Authentication_registration_binds_the_named_section_and_lifetime_defaults(bool overrideLifetimes)
    {
        var data = new Dictionary<string, string?>
        {
            ["JwtOptions:Issuer"] = "service",
            ["JwtOptions:Audience"] = "client",
            ["JwtOptions:SigningKey"] = new string('a', 33)
        };
        if (overrideLifetimes)
        {
            data["JwtOptions:AccessTokenMinutes"] = "17";
            data["JwtOptions:RefreshTokenDays"] = "23";
        }

        using var provider = AuthenticationProvider(data);
        await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);
        var options = provider.GetRequiredService<IOptions<JwtOptions>>().Value;
        Assert.Equal("service", options.Issuer);
        Assert.Equal("client", options.Audience);
        CheckValue(data["JwtOptions:SigningKey"], options.SigningKey, "Bound SigningKey");
        Assert.Equal(overrideLifetimes ? 17 : 30, options.AccessTokenMinutes);
        Assert.Equal(overrideLifetimes ? 23 : 7, options.RefreshTokenDays);
    }

    [Theory]
    [InlineData("JwtOptions")]
    [InlineData("Jwt")]
    public async Task Startup_and_options_resolution_reject_invalid_or_misplaced_settings(string section)
    {
        var misplaced = section == "Jwt";
        using var provider = AuthenticationProvider(new Dictionary<string, string?>
        {
            [$"{section}:SigningKey"] = misplaced ? new string('a', 33) : "replace-with",
            [$"{section}:Issuer"] = "service",
            [$"{section}:Audience"] = "client"
        });
        Diagnostic[] expected = misplaced ? [KeyRequired, IssuerRequired, AudienceRequired] : [KeyShort, SampleKey];
        var startup = provider.GetRequiredService<IAsyncStartupValidator>();
        var options = provider.GetRequiredService<IOptions<JwtOptions>>();
        var startupFailure = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
            await startup.ValidateAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        var resolutionFailure = Assert.Throws<OptionsValidationException>(() => options.Value);
        foreach (var error in new[] { startupFailure, resolutionFailure })
        {
            Assert.Equal(typeof(JwtOptions), error.OptionsType);
            foreach (var diagnostic in expected)
            {
                Assert.True(error.Failures.Any(value => value.Contains(diagnostic.Message, StringComparison.Ordinal)),
                    $"Expected a binding diagnostic for {diagnostic.Member}.");
            }
        }
    }

    private static ServiceProvider AuthenticationProvider(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.ConfigureJwtAuth();
        return services.BuildServiceProvider();
    }

    private sealed class UiCulture : IDisposable
    {
        private readonly CultureInfo original = CultureInfo.CurrentUICulture;
        public UiCulture(string name) => CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        public void Dispose() => CultureInfo.CurrentUICulture = original;
    }

    private sealed record Rule(string Property, string Code, string Key);

    private static readonly Rule FirstRequired = new("FirstName", "NotEmptyValidator", "Validation.FirstNameRequired");
    private static readonly Rule FirstLong = new("FirstName", "MaximumLengthValidator", "Validation.FirstNameMaxLength");
    private static readonly Rule LastRequired = new("LastName", "NotEmptyValidator", "Validation.LastNameRequired");
    private static readonly Rule LastLong = new("LastName", "MaximumLengthValidator", "Validation.LastNameMaxLength");
    private static readonly Rule EmailRequired = new("Email", "NotEmptyValidator", "Validation.EmailRequired");
    private static readonly Rule EmailInvalid = new("Email", "EmailValidator", "Validation.EmailInvalid");
    private static readonly Rule UserRequired = new("UserName", "NotEmptyValidator", "Validation.UsernameRequired");
    private static readonly Rule UserShort = new("UserName", "MinimumLengthValidator", "Validation.UsernameMinLength");
    private static readonly Rule UserLong = new("UserName", "MaximumLengthValidator", "Validation.UsernameMaxLength");
    private static readonly Rule PasswordRequired = new("Password", "NotEmptyValidator", "Validation.PasswordRequired");
    private static readonly Rule PasswordShort = new("Password", "MinimumLengthValidator", "Validation.PasswordMinLength");
    private static readonly Rule ConfirmRequired = new("ConfirmPassword", "NotEmptyValidator", "Validation.PasswordConfirmationRequired");
    private static readonly Rule Mismatch = new("ConfirmPassword", "EqualValidator", "Validation.PasswordsDoNotMatch");
    private static readonly Rule PhoneLong = new("PhoneNumber", "MaximumLengthValidator", "Validation.PhoneNumberMaxLength");

    private sealed record Input(string? First, string? Last, string? Email, string? User, string? Password,
        string? Confirmation, string? Phone = null, string? Origin = null)
    {
        public static Input Valid { get; } = new("Ada", "Example", "a@b", "ada", new string('p', 6), new string('p', 6));

        public static Input Read(RegisterUserCommand command) => new(command.FirstName, command.LastName, command.Email,
            command.UserName, command.Password, command.ConfirmPassword, command.PhoneNumber, command.Origin);

        public RegisterUserCommand Create() => new()
        {
            FirstName = First!,
            LastName = Last!,
            Email = Email!,
            UserName = User!,
            Password = Password!,
            ConfirmPassword = Confirmation!,
            PhoneNumber = Phone,
            Origin = Origin
        };

        public string? Attempted(string property) => property switch
        {
            "FirstName" => First,
            "LastName" => Last,
            "Email" => Email,
            "UserName" => User,
            "Password" => Password,
            "ConfirmPassword" => Confirmation,
            "PhoneNumber" => Phone,
            _ => throw new ArgumentOutOfRangeException(nameof(property))
        };
    }

    private sealed class LookupRecorder : IStringLocalizer<SharedResources>
    {
        public List<string> Lookups { get; } = [];
        public LocalizedString this[string name] => Resolve(name);
        public LocalizedString this[string name, params object[] arguments] => Resolve(name);
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
            throw new InvalidOperationException("Validation should address individual resources.");

        public static string Text(string key) => $"Message<{key}>";

        private LocalizedString Resolve(string key)
        {
            Lookups.Add(key);
            return new LocalizedString(key, Text(key));
        }
    }

    private static Task CheckRegistration(Input input, params Rule[] expected) =>
        CheckCommand(input.Create(), input, expected);

    private static async Task CheckCommand(RegisterUserCommand command, Input input, Rule[] expected)
    {
        var lookup = new LookupRecorder();
        var validator = new RegisterUserCommandValidator(lookup);
        Assert.Empty(lookup.Lookups);
        CheckValue(input, Input.Read(command), "Initial registration input");
        CheckSynchronously(validator, lookup, command, input, expected);

        lookup.Lookups.Clear();
        var asynchronous = await validator.ValidateAsync(command, TestContext.Current.CancellationToken).ConfigureAwait(true);
        Assert.Equal(expected.Length == 0, asynchronous.IsValid);
        CheckFailures(asynchronous.Errors, input, expected, LookupRecorder.Text);
        Assert.Equal(expected.Select(error => error.Key), lookup.Lookups);
        CheckValue(input, Input.Read(command), "Input after asynchronous validation");
    }

    private static void CheckSynchronously(RegisterUserCommandValidator validator, LookupRecorder lookup,
        RegisterUserCommand command, Input input, Rule[] expected)
    {
        var synchronous = validator.Validate(command);
        Assert.Equal(expected.Length == 0, synchronous.IsValid);
        CheckFailures(synchronous.Errors, input, expected, LookupRecorder.Text);
        Assert.Equal(expected.Select(error => error.Key), lookup.Lookups);
        CheckValue(input, Input.Read(command), "Input after synchronous validation");
    }

    private static void CheckFailures(List<ValidationFailure> actual, Input input, Rule[] expected,
        Func<string, string> message)
    {
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            var rule = expected[i];
            var failure = actual[i];
            Assert.Equal(rule.Property, failure.PropertyName);
            Assert.Equal(rule.Code, failure.ErrorCode);
            Assert.Equal(Severity.Error, failure.Severity);
            CheckValue(input.Attempted(rule.Property), failure.AttemptedValue, $"{rule.Property} attempted value");
            CheckValue(message(rule.Key), failure.ErrorMessage, rule.Key);
        }
    }

    [Fact]
    public async Task Missing_fields_have_independent_required_and_equality_rules()
    {
        await CheckCommand(new RegisterUserCommand(), new Input(null, null, null, null, null, null),
            [FirstRequired, LastRequired, EmailRequired, UserRequired, PasswordRequired, ConfirmRequired]);
        await CheckRegistration(Input.Valid with { First = null }, FirstRequired);
        await CheckRegistration(Input.Valid with { Last = null }, LastRequired);
        await CheckRegistration(Input.Valid with { Email = null }, EmailRequired);
        await CheckRegistration(Input.Valid with { User = null }, UserRequired);
        await CheckRegistration(Input.Valid with { Password = null }, PasswordRequired, Mismatch);
        await CheckRegistration(Input.Valid with { Confirmation = null }, ConfirmRequired, Mismatch);
        await CheckRegistration(Input.Valid with { Confirmation = "" }, ConfirmRequired, Mismatch);
        await CheckRegistration(Input.Valid with { Password = null, Confirmation = "" }, PasswordRequired, ConfirmRequired, Mismatch);
        await CheckRegistration(Input.Valid with { Password = "", Confirmation = null },
            PasswordRequired, PasswordShort, ConfirmRequired, Mismatch);
    }

    [Fact]
    public async Task Blank_inputs_accumulate_distinct_failures_in_declaration_order()
    {
        await CheckRegistration(new Input("", "", "", "", "", ""),
            FirstRequired, LastRequired, EmailRequired, EmailInvalid, UserRequired, UserShort,
            PasswordRequired, PasswordShort, ConfirmRequired);
        await CheckRegistration(new Input(" ", " ", " ", " ", " ", " ", new string('0', 21)),
            FirstRequired, LastRequired, EmailRequired, EmailInvalid, UserRequired, UserShort,
            PasswordRequired, PasswordShort, ConfirmRequired, PhoneLong);
        var spaces = new string(' ', 6);
        await CheckRegistration(Input.Valid with
        {
            First = new string(' ', 101),
            User = new string(' ', 51),
            Password = spaces,
            Confirmation = spaces
        }, FirstRequired, FirstLong, UserRequired, UserLong, PasswordRequired, ConfirmRequired);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(50)]
    public async Task Inclusive_limits_allow_minimal_email_and_matching_six_unit_passwords(int usernameLength)
    {
        await CheckRegistration(Input.Valid with
        {
            First = new string('a', 100),
            Last = new string('b', 100),
            User = new string('c', usernameLength),
            Phone = new string('?', 20)
        });
    }

    [Fact]
    public async Task Excess_lengths_count_padding_and_surrogate_pairs_in_the_original_values()
    {
        await CheckRegistration(Input.Valid with
        {
            First = new string('a', 99) + "\U0001F30D",
            Last = new string('b', 100) + " ",
            Email = "a@@b",
            User = new string('c', 49) + "\U0001F30D",
            Confirmation = new string('q', 6),
            Phone = new string('0', 19) + "\U0001F30D"
        }, FirstLong, LastLong, EmailInvalid, UserLong, Mismatch, PhoneLong);
        await CheckRegistration(Input.Valid with { User = "ab" }, UserShort);
        var shortValue = new string('a', 5);
        await CheckRegistration(Input.Valid with { Password = shortValue, Confirmation = shortValue }, PasswordShort);
    }

    [Theory]
    [InlineData("a@b", true)]
    [InlineData(" a@b ", true)]
    [InlineData("x y@b c", true)]
    [InlineData(" @ ", true)]
    [InlineData("a.b", false)]
    [InlineData("@b", false)]
    [InlineData("a@", false)]
    [InlineData("x@y@z", false)]
    public async Task Email_validation_only_requires_one_interior_at_sign(string email, bool valid)
    {
        Rule[] errors = valid ? [] : [EmailInvalid];
        await CheckRegistration(Input.Valid with { Email = email }, errors);
    }

    [Fact]
    public async Task Password_comparison_preserves_case_spaces_and_distinct_Unicode_representations()
    {
        var password = new string('a', 5) + "b";
        await CheckRegistration(Input.Valid with { Password = password, Confirmation = password.ToUpperInvariant() }, Mismatch);
        await CheckRegistration(Input.Valid with { Password = password, Confirmation = password + " " }, Mismatch);
        await CheckRegistration(Input.Valid with { Password = password + "\u00e9", Confirmation = password + "e\u0301" }, Mismatch);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unformatted text")]
    public async Task Arbitrary_phone_and_origin_and_unrestricted_alphabets_are_preserved(string? phone)
    {
        var padded = "  a   ";
        await CheckRegistration(new Input(" + ", "\U0001F30D", new string('a', 300) + "@b", " + ", padded,
            padded, phone, "not a URL " + new string('?', 300)));
        var longValue = new string('v', 512);
        await CheckRegistration(Input.Valid with { Password = longValue, Confirmation = longValue });
    }

    [Fact]
    public void One_validator_resolves_all_messages_from_the_current_culture_at_validation_time()
    {
        using var provider = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var localizer = provider.GetRequiredService<IStringLocalizer<SharedResources>>();
        var validator = new RegisterUserCommandValidator(localizer);
        var resources = new ResourceManager(typeof(SharedResources));
        foreach (var culture in new[] { "en", "ar-OM", "en" })
        {
            using var scope = new UiCulture(culture);
            var catalogCulture = culture == "en" ? CultureInfo.InvariantCulture : CultureInfo.CurrentUICulture;
            var catalog = resources.GetResourceSet(catalogCulture, createIfNotExists: true, tryParents: false);
            Assert.NotNull(catalog);
            var messages = new Dictionary<string, string>(StringComparer.Ordinal);

            string Resolve(string key)
            {
                var item = localizer[key];
                Assert.False(item.ResourceNotFound, $"Missing {culture} resource {key}.");
                Assert.Equal(key, item.Name);
                Assert.False(string.IsNullOrWhiteSpace(item.Value));
                Assert.Equal(catalog.GetString(key), item.Value);
                messages[key] = item.Value;
                return item.Value;
            }

            var empty = new Input("", "", "", "", "", "");
            var oversize = new Input(new string('a', 101), new string('b', 101), "a@@b",
                new string('u', 51), new string('p', 6), new string('q', 6), new string('0', 21));
            CheckFailures(validator.Validate(empty.Create()).Errors, empty,
                [FirstRequired, LastRequired, EmailRequired, EmailInvalid, UserRequired, UserShort,
                 PasswordRequired, PasswordShort, ConfirmRequired], Resolve);
            CheckFailures(validator.Validate(oversize.Create()).Errors, oversize,
                [FirstLong, LastLong, EmailInvalid, UserLong, Mismatch, PhoneLong], Resolve);
            Assert.Equal(14, messages.Count);
            if (culture == "ar-OM")
            {
                ReportArabicText(messages);
            }
        }
    }

    // Measure the pinned catalog without requiring damaged translations to remain damaged.
    private void ReportArabicText(Dictionary<string, string> messages)
    {
        var arabic = messages.Values.Count(text => text.Any(ch =>
            char.IsLetter(ch) && ch is >= '\u0600' and <= '\u06ff'));
        var questionMarks = messages.Values.Count(text => text.Contains('?', StringComparison.Ordinal));
        output.WriteLine($"All {messages.Count} ar-OM keys resolved. {arabic} values contain Arabic letters. " +
            $"{questionMarks} contain literal question marks.");
    }

    [Fact]
    public void A_missing_command_is_rejected_before_localization()
    {
        var lookup = new LookupRecorder();
        var validator = new RegisterUserCommandValidator(lookup);
        RegisterUserCommand missing = null!;
        Assert.Throws<InvalidOperationException>(() => validator.Validate(missing));
        Assert.Empty(lookup.Lookups);
    }

    [Fact]
    public async Task Pre_cancellation_stops_validation_before_lookups()
    {
        var lookup = new LookupRecorder();
        var validator = new RegisterUserCommandValidator(lookup);
        var canceled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            validator.ValidateAsync(new RegisterUserCommand(), canceled));
        Assert.Empty(lookup.Lookups);
    }

    [Fact]
    public async Task Pipeline_dispatches_only_valid_uncanceled_commands_and_returns_the_next_result()
    {
        var validator = new RegisterUserCommandValidator(new LookupRecorder());
        var pipeline = new ValidationBehavior<RegisterUserCommand, RegisterUserResponse>([validator]);
        var valid = Input.Valid.Create();
        var invalid = Input.Valid with { Email = "invalid" };
        var expected = new RegisterUserResponse("synthetic-user");
        var token = TestContext.Current.CancellationToken;
        var calls = 0;

        ValueTask<RegisterUserResponse> Next(RegisterUserCommand command, CancellationToken cancellationToken)
        {
            calls++;
            Assert.Same(valid, command);
            Assert.Equal(token, cancellationToken);
            return ValueTask.FromResult(expected);
        }

        var failure = await Assert.ThrowsAsync<ValidationException>(async () =>
            await pipeline.Handle(invalid.Create(), Next, token).ConfigureAwait(true));
        CheckFailures(failure.Errors.ToList(), invalid, [EmailInvalid], LookupRecorder.Text);
        Assert.Equal(0, calls);

        var canceled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await pipeline.Handle(valid, Next, canceled).ConfigureAwait(true));
        Assert.Equal(0, calls);

        var response = await pipeline.Handle(valid, Next, token);
        Assert.Same(expected, response);
        Assert.Equal(1, calls);
    }
}
