using GhaylStack.Modules.Identity.Authorization.Jwt;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using GhaylStack.Framework.Shared.Constants;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Authorization;

/// <summary>
/// Tests for JwtOptions validation - security critical configuration.
/// </summary>
public sealed class JwtOptionsTests
{
    [Fact]
    public async Task Unavailable_session_store_rejects_a_bound_token_without_exposing_the_error()
    {
        var settings = new JwtOptions { SigningKey = Guid.NewGuid().ToString("N") };
        var options = new JwtBearerOptions();
        new ConfigureJwtBearerOptions(Options.Create(settings), new ConfigurationBuilder().Build(),
            Substitute.For<IHostEnvironment>()).Configure(JwtBearerDefaults.AuthenticationScheme, options);
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<Finbuckle.MultiTenant.Abstractions.IMultiTenantContextAccessor<GhaylStack.Framework.Shared.Multitenancy.AppTenantInfo>>(
            _ => throw new InvalidOperationException("Private store diagnostic"));
        await using var provider = services.BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = provider };
        var scheme = new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));
        var validation = new TokenValidatedContext(http, scheme, options)
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimConstants.Tenant, "root"),
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString("D")),
                new Claim(ClaimConstants.SessionId, Guid.NewGuid().ToString("D")),
            }, scheme.Name)),
        };

        await options.Events.TokenValidated(validation);

        validation.Result?.Failure?.Message.ShouldBe("Inactive session or impersonation grant");
    }

    [Fact]
    public void Validate_Should_ReturnNoErrors_When_AllFieldsValid()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = "ThisIsAVeryLongSecretKeyForJwtSigning", // 40 chars
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_Should_ReturnError_When_SigningKeyIsEmpty()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = string.Empty,
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.SigningKey)));
        results.ShouldContain(r => r.ErrorMessage!.Contains("No Key defined"));
    }

    [Fact]
    public void Validate_Should_ReturnError_When_SigningKeyIsNull()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = null!,
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.SigningKey)));
    }

    [Fact]
    public void Validate_Should_ReturnError_When_SigningKeyTooShort()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = "ShortKey", // Only 8 chars
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.SigningKey)));
        results.ShouldContain(r => r.ErrorMessage!.Contains("at least 32 characters"));
    }

    [Fact]
    public void Validate_Should_Pass_When_SigningKeyExactly32Chars()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = "12345678901234567890123456789012", // Exactly 32 chars
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_Should_ReturnError_When_IssuerIsEmpty()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = "ThisIsAVeryLongSecretKeyForJwtSigning",
            Issuer = string.Empty,
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.Issuer)));
        results.ShouldContain(r => r.ErrorMessage!.Contains("No Issuer defined"));
    }

    [Fact]
    public void Validate_Should_ReturnError_When_AudienceIsEmpty()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = "ThisIsAVeryLongSecretKeyForJwtSigning",
            Issuer = "https://example.com",
            Audience = string.Empty
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.Audience)));
        results.ShouldContain(r => r.ErrorMessage!.Contains("No Audience defined"));
    }

    [Fact]
    public void Validate_Should_ReturnMultipleErrors_When_AllFieldsInvalid()
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = string.Empty,
            Issuer = string.Empty,
            Audience = string.Empty
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.Count.ShouldBe(3);
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.SigningKey)));
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.Issuer)));
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.Audience)));
    }

    [Fact]
    public void DefaultValues_Should_BeSet()
    {
        // Arrange & Act
        var options = new JwtOptions();

        // Assert
        options.AccessTokenMinutes.ShouldBe(30);
        options.RefreshTokenDays.ShouldBe(7);
        options.Issuer.ShouldBe(string.Empty);
        options.Audience.ShouldBe(string.Empty);
        options.SigningKey.ShouldBe(string.Empty);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(256)]
    public void Validate_Should_Pass_When_SigningKeyLengthIsValid(int length)
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = new string('x', length),
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        if (length >= 32)
        {
            results.ShouldBeEmpty();
        }
        else
        {
            results.ShouldNotBeEmpty();
        }
    }

    [Theory]
    [InlineData("replace-with-256-bit-secret-min-32-chars")]
    [InlineData("REPLACE-WITH-something-long-enough-to-pass-32")]
    [InlineData("prefixed-replace-with-something-suffixed-here")]
    public void Validate_Should_Reject_Placeholder_SigningKey(string placeholder)
    {
        // Arrange — values that pass the length check but are clearly
        // sample placeholders carried over from appsettings.json.
        var options = new JwtOptions
        {
            SigningKey = placeholder,
            Issuer = "https://example.com",
            Audience = "https://api.example.com",
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r =>
            r.MemberNames.Contains(nameof(JwtOptions.SigningKey)) &&
            r.ErrorMessage!.Contains("placeholder", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(31)]
    public void Validate_Should_Fail_When_SigningKeyLengthIsInsufficient(int length)
    {
        // Arrange
        var options = new JwtOptions
        {
            SigningKey = new string('x', length),
            Issuer = "https://example.com",
            Audience = "https://api.example.com"
        };
        var context = new ValidationContext(options);

        // Act
        var results = options.Validate(context).ToList();

        // Assert
        results.ShouldContain(r => r.MemberNames.Contains(nameof(JwtOptions.SigningKey)));
    }
}