using AutoFixture;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.RegisterUser;
using GhaylStack.Modules.Identity.Features.v1.Users.RegisterUser;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class RegisterUserCommandHandlerTests
{
    private readonly Fixture _values = new();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly RegisterUserCommandHandler _handler;

    public RegisterUserCommandHandlerTests() => _handler = new(_users);

    [Fact]
    public async Task Handle_Should_ReturnRegisteredUserId_When_RegistrationIsSuccessful()
    {
        var registration = JohnDoe();
        var assignedId = _values.Create<string>();
        _users.RegisterAsync(
            "John", "Doe", "john.doe@example.com", "johndoe",
            "Password123!", "Password123!", "+1234567890", "web",
            Arg.Any<CancellationToken>()).Returns(assignedId);

        var registered = await _handler.Handle(registration, CancellationToken.None);

        registered.ShouldNotBeNull();
        registered.UserId.ShouldBe(assignedId);
    }

    [Fact]
    public async Task Handle_Should_CallUserServiceWithCorrectParameters_When_RegistrationIsRequested()
    {
        var registration = new RegisterUserCommand
        {
            FirstName = "Jane",
            LastName = "Smith",
            Email = "jane.smith@example.com",
            UserName = "janesmith",
            Password = "SecurePass456!",
            ConfirmPassword = "SecurePass456!",
            PhoneNumber = "+9876543210",
            Origin = "mobile"
        };
        AcceptRegistration();

        await _handler.Handle(registration, CancellationToken.None);

        await _users.Received(1).RegisterAsync(
            "Jane", "Smith", "jane.smith@example.com", "janesmith",
            "SecurePass456!", "SecurePass456!", "+9876543210", "mobile",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Should_HandleNullPhoneNumber_When_NotProvided()
    {
        var registration = TestAccount(phone: null, origin: "web");
        AcceptRegistration();

        await _handler.Handle(registration, CancellationToken.None);

        await _users.Received(1).RegisterAsync(
            "Test", "User", "test@example.com", "testuser",
            "Password123!", "Password123!", string.Empty, "web",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Should_HandleNullOrigin_When_NotProvided()
    {
        var registration = TestAccount(phone: "+1234567890", origin: null);
        AcceptRegistration();

        await _handler.Handle(registration, CancellationToken.None);

        await _users.Received(1).RegisterAsync(
            "Test", "User", "test@example.com", "testuser",
            "Password123!", "Password123!", "+1234567890", string.Empty,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Should_ThrowException_When_UserServiceThrows()
    {
        var registration = JohnDoe();
        _users.RegisterAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Email already exists"));

        var error = await Should.ThrowAsync<InvalidOperationException>(
            async () => await _handler.Handle(registration, CancellationToken.None).ConfigureAwait(true));

        error.Message.ShouldBe("Email already exists");
    }

    [Fact]
    public async Task Handle_Should_ThrowArgumentNullException_When_CommandIsNull()
    {
        await Should.ThrowAsync<ArgumentNullException>(
            async () => await _handler.Handle(null!, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task Handle_Should_PassCancellationToken_ToUserService()
    {
        using var request = new CancellationTokenSource();
        var registration = TestAccount(phone: "+1234567890", origin: "web");
        _users.RegisterAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            request.Token).Returns(_values.Create<string>());

        await _handler.Handle(registration, request.Token);

        await _users.Received(1).RegisterAsync(
            "Test", "User", "test@example.com", "testuser",
            "Password123!", "Password123!", "+1234567890", "web",
            request.Token);
    }

    [Fact]
    public async Task Handle_Should_HandleEmptyStrings_When_ProvidedInCommand()
    {
        var registration = TestAccount(phone: "", origin: "", firstName: "", lastName: "");
        var assignedId = AcceptRegistration();

        var registered = await _handler.Handle(registration, CancellationToken.None);

        registered.UserId.ShouldBe(assignedId);
        await _users.Received(1).RegisterAsync(
            "", "", "test@example.com", "testuser",
            "Password123!", "Password123!", "", "",
            Arg.Any<CancellationToken>());
    }

    private string AcceptRegistration()
    {
        var assignedId = _values.Create<string>();
        _users.RegisterAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>()).Returns(assignedId);
        return assignedId;
    }

    private static RegisterUserCommand JohnDoe() => new()
    {
        FirstName = "John",
        LastName = "Doe",
        Email = "john.doe@example.com",
        UserName = "johndoe",
        Password = "Password123!",
        ConfirmPassword = "Password123!",
        PhoneNumber = "+1234567890",
        Origin = "web"
    };

    private static RegisterUserCommand TestAccount(
        string? phone, string? origin, string firstName = "Test", string lastName = "User") => new()
    {
        FirstName = firstName,
        LastName = lastName,
        Email = "test@example.com",
        UserName = "testuser",
        Password = "Password123!",
        ConfirmPassword = "Password123!",
        PhoneNumber = phone,
        Origin = origin
    };
}
