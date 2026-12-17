using AutoFixture;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.RefreshToken;
using GhaylStack.Modules.Identity.Features.v1.Tokens.RefreshToken;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using GhaylStack.Framework.Core.Exceptions;

namespace Identity.Tests.Handlers;

/// <summary>
/// Tests for RefreshTokenCommandHandler - handles token refresh flow.
/// </summary>
public sealed class RefreshTokenCommandHandlerTests
{
    private static bool HasBinding(IEnumerable<Claim> issued, IEnumerable<Claim> original)
    {
        var claims = issued.ToList();
        return original.All(claims.Contains) &&
            Guid.TryParse(claims.Single(c => c.Type == ClaimConstants.SessionId).Value, out var id) && id != Guid.Empty;
    }

    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly IIdentityService _identityService;
    private readonly ITokenService _tokenService;
    private readonly ISecurityAudit _securityAudit;
    private readonly IRequestContext _requestContext;
    private readonly ISessionService _sessionService;
    private readonly RefreshTokenCommandHandler _sut;
    private readonly IFixture _fixture;

    public RefreshTokenCommandHandlerTests()
    {
        _identityService = Substitute.For<IIdentityService>();
        _tokenService = Substitute.For<ITokenService>();
        _securityAudit = Substitute.For<ISecurityAudit>();
        _requestContext = Substitute.For<IRequestContext>();
        _sessionService = Substitute.For<ISessionService>();

        _sut = new RefreshTokenCommandHandler(
            _identityService,
            _tokenService,
            _securityAudit,
            _requestContext,
            _sessionService,
            Substitute.For<ILogger<RefreshTokenCommandHandler>>());

        _fixture = new Fixture();
    }

    #region Handle - Happy Path Tests

    [Fact]
    public async Task Handle_Should_ReturnNewTokens_When_RefreshTokenIsValid()
    {
        // Arrange
        var oldAccessToken = CreateValidJwtToken("user123", "test@example.com");
        var command = new RefreshTokenCommand(oldAccessToken, "valid-refresh-token");

        var userId = "user123";
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, "TestUser"),
            new(ClaimTypes.Email, "test@example.com")
        };

        var newToken = new TokenResponse(
            AccessToken: _fixture.Create<string>(),
            RefreshToken: _fixture.Create<string>(),
            RefreshTokenExpiresAt: DateTime.UtcNow.AddDays(7),
            AccessTokenExpiresAt: DateTime.UtcNow.AddHours(1));

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((userId, claims));

        _sessionService.ResolveRotationAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((true, (Guid?)_sessionId));

        _tokenService.IssueAsync(userId, Arg.Is<IEnumerable<Claim>>(issued => HasBinding(issued, claims) && issued.Single(c => c.Type == ClaimConstants.SessionId).Value == _sessionId.ToString("D")), null, Arg.Any<CancellationToken>())
            .Returns(newToken);

        // Act
        var result = await _sut.Handle(command, CancellationToken.None);

        // Assert
        result.ShouldNotBeNull();
        result.Token.ShouldBe(newToken.AccessToken);
        result.RefreshToken.ShouldBe(newToken.RefreshToken);
        result.RefreshTokenExpiryTime.ShouldBe(newToken.RefreshTokenExpiresAt);
    }

    [Fact]
    public async Task Handle_Should_CallAllServicesWithCorrectParameters_When_RefreshTokenIsValid()
    {
        // Arrange
        var command = new RefreshTokenCommand("access-token", "refresh-token");
        var userId = _fixture.Create<string>();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
        var newToken = _fixture.Create<TokenResponse>();

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((userId, claims));

        _sessionService.ResolveRotationAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((true, (Guid?)_sessionId));

        _tokenService.IssueAsync(userId, Arg.Is<IEnumerable<Claim>>(issued => HasBinding(issued, claims) && issued.Single(c => c.Type == ClaimConstants.SessionId).Value == _sessionId.ToString("D")), null, Arg.Any<CancellationToken>())
            .Returns(newToken);

        // Act
        await _sut.Handle(command, CancellationToken.None);

        // Assert
        await _identityService.Received(1).ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>());
        await _sessionService.Received(1).ResolveRotationAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _tokenService.Received(1).IssueAsync(userId, Arg.Is<IEnumerable<Claim>>(issued => HasBinding(issued, claims) && issued.Single(c => c.Type == ClaimConstants.SessionId).Value == _sessionId.ToString("D")), null, Arg.Any<CancellationToken>());
        await _sessionService.Received(1).RotateAsync(userId, command.RefreshToken, newToken, _sessionId, false,
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _securityAudit.Received(1).TokenRevokedAsync(userId, "test-client", "RefreshTokenRotated", Arg.Any<CancellationToken>());
        await _securityAudit.Received(1).TokenIssuedAsync(userId, Arg.Any<string>(), "test-client", Arg.Any<string>(), newToken.AccessTokenExpiresAt, Arg.Any<CancellationToken>());
    }

    #endregion

    #region Handle - Invalid Refresh Token Tests

    [Fact]
    public async Task Handle_Should_ThrowUnauthorizedException_When_RefreshTokenIsInvalid()
    {
        // Arrange
        var command = new RefreshTokenCommand("access-token", "invalid-refresh-token");

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((ValueTuple<string, IReadOnlyList<Claim>>?)null);

        // Act & Assert
        var exception = await Should.ThrowAsync<UnauthorizedException>(
            async () => await _sut.Handle(command, CancellationToken.None));

        exception.Message.ShouldBe("Invalid refresh token.");
    }

    [Fact]
    public async Task Handle_Should_AuditTokenRevocation_When_RefreshTokenIsInvalid()
    {
        // Arrange
        var command = new RefreshTokenCommand("access-token", "invalid-refresh-token");

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((ValueTuple<string, IReadOnlyList<Claim>>?)null);

        // Act
        await Should.ThrowAsync<UnauthorizedException>(
            async () => await _sut.Handle(command, CancellationToken.None));

        // Assert
        await _securityAudit.Received(1).TokenRevokedAsync("unknown", "test-client", "InvalidRefreshToken", Arg.Any<CancellationToken>());
    }

    #endregion

    #region Handle - Session Validation Tests

    [Fact]
    public async Task Handle_Should_ThrowUnauthorizedException_When_SessionIsRevoked()
    {
        // Arrange
        var command = new RefreshTokenCommand("access-token", "valid-refresh-token");
        var userId = _fixture.Create<string>();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((userId, claims));

        _sessionService.ResolveRotationAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((false, (Guid?)_sessionId));

        // Act & Assert
        var exception = await Should.ThrowAsync<UnauthorizedException>(
            async () => await _sut.Handle(command, CancellationToken.None));

        exception.Message.ShouldBe("Session has been revoked.");
    }

    [Fact]
    public async Task Handle_Should_AuditSessionRevocation_When_SessionIsRevoked()
    {
        // Arrange
        var command = new RefreshTokenCommand("access-token", "valid-refresh-token");
        var userId = _fixture.Create<string>();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((userId, claims));

        _sessionService.ResolveRotationAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((false, (Guid?)_sessionId));

        // Act
        await Should.ThrowAsync<UnauthorizedException>(
            async () => await _sut.Handle(command, CancellationToken.None));

        // Assert
        await _securityAudit.Received(1).TokenRevokedAsync(userId, "test-client", "SessionRevoked", Arg.Any<CancellationToken>());
    }

    #endregion

    #region Handle - Access Token Subject Mismatch Tests

    [Fact]
    public async Task Handle_Should_ThrowUnauthorizedException_When_AccessTokenSubjectMismatch()
    {
        // Arrange
        var wrongAccessToken = CreateValidJwtToken("different-user", "other@example.com");
        var command = new RefreshTokenCommand(wrongAccessToken, "valid-refresh-token");
        var userId = "original-user";
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, Arg.Any<CancellationToken>())
            .Returns((userId, claims));

        _sessionService.ResolveRotationAsync(userId, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((true, (Guid?)_sessionId));

        // Act & Assert
        var exception = await Should.ThrowAsync<UnauthorizedException>(
            async () => await _sut.Handle(command, CancellationToken.None));

        exception.Message.ShouldBe("Access token subject mismatch.");
    }

    #endregion

    #region Handle - Null Command Tests

    [Fact]
    public async Task Handle_Should_ThrowArgumentNullException_When_CommandIsNull()
    {
        // Act & Assert
        await Should.ThrowAsync<ArgumentNullException>(async () =>
            await _sut.Handle(null!, CancellationToken.None));
    }

    #endregion

    #region Handle - CancellationToken Tests

    [Fact]
    public async Task Handle_Should_PassCancellationToken_ToAllServices()
    {
        // Arrange
        var command = new RefreshTokenCommand("access-token", "refresh-token");
        var userId = _fixture.Create<string>();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId) };
        var newToken = _fixture.Create<TokenResponse>();
        using var cts = new CancellationTokenSource();
        var cancellationToken = cts.Token;

        _requestContext.ClientId.Returns("test-client");

        _identityService.ValidateRefreshTokenAsync(command.RefreshToken, cancellationToken)
            .Returns((userId, claims));

        _sessionService.ResolveRotationAsync(userId, Arg.Any<string>(), cancellationToken)
            .Returns((true, (Guid?)_sessionId));

        _tokenService.IssueAsync(userId, Arg.Is<IEnumerable<Claim>>(issued => HasBinding(issued, claims) && issued.Single(c => c.Type == ClaimConstants.SessionId).Value == _sessionId.ToString("D")), null, cancellationToken)
            .Returns(newToken);

        // Act
        await _sut.Handle(command, cancellationToken);

        // Assert
        await _identityService.Received(1).ValidateRefreshTokenAsync(command.RefreshToken, cancellationToken);
        await _sessionService.Received(1).ResolveRotationAsync(userId, Arg.Any<string>(), cancellationToken);
        await _tokenService.Received(1).IssueAsync(userId, Arg.Is<IEnumerable<Claim>>(issued => HasBinding(issued, claims) && issued.Single(c => c.Type == ClaimConstants.SessionId).Value == _sessionId.ToString("D")), null, cancellationToken);
        await _sessionService.Received(1).RotateAsync(userId, command.RefreshToken, newToken, _sessionId, false,
            Arg.Any<string>(), Arg.Any<string>(), cancellationToken);
    }

    #endregion

    #region Helper Methods

    private static string CreateValidJwtToken(string userId, string email)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("test-signing-key-that-is-at-least-32-bytes-long"));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim(ClaimTypes.Email, email)
        };
        var token = new JwtSecurityToken(
            claims: claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    #endregion
}