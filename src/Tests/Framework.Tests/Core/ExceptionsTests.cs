using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using Shouldly;
using Xunit;

namespace Framework.Tests.Core;

public sealed class ExceptionsTests
{
    [Fact]
    public void Ctor_Should_DefaultToInternalServerError_When_ParameterlessUsed()
    {
        var failure = new CustomException();

        ExpectDefault(failure, HttpStatusCode.InternalServerError, "An error occurred.");
        failure.ErrorMessages.ShouldBeEmpty();
    }

    [Fact]
    public void Ctor_Should_SetMessage_When_MessageOnlyProvided()
    {
        var failure = new CustomException("boom");

        ExpectOverride(failure, "boom", HttpStatusCode.InternalServerError);
        failure.ErrorMessages.ShouldBeEmpty();
    }

    [Fact]
    public void Ctor_Should_SetErrorsAndStatusCode_When_FullArgsProvided()
    {
        var failure = new CustomException("bad request", ["first", "second"], HttpStatusCode.BadRequest);

        ExpectOverride(failure, "bad request", HttpStatusCode.BadRequest);
        var details = failure.ErrorMessages;
        details.Count.ShouldBe(2);
        details.ShouldContain("first");
        details.ShouldContain("second");
    }

    [Fact]
    public void Ctor_Should_DefaultToEmptyErrors_When_NullErrorsProvided()
    {
        List<string>? missingDetails = null;
        var failure = new CustomException("msg", missingDetails, HttpStatusCode.Conflict);

        var details = failure.ErrorMessages;
        details.ShouldNotBeNull();
        details.ShouldBeEmpty();
        failure.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public void Ctor_Should_PreserveInnerException_When_InnerProvided()
    {
        var cause = new InvalidOperationException("inner");
        var failure = new CustomException("outer", cause, HttpStatusCode.ServiceUnavailable);

        failure.InnerException.ShouldBeSameAs(cause);
        failure.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        failure.ErrorMessages.ShouldBeEmpty();
    }

    [Fact]
    public void NotFoundException_Should_BeCustomException_When_TypeChecked()
    {
        Exception missing = new NotFoundException();

        missing.ShouldBeAssignableTo<CustomException>();
    }

    [Fact]
    public void NotFoundException_Should_Map404_When_Constructed()
    {
        var fallback = new NotFoundException();
        var named = new NotFoundException("missing user");
        var detailed = new NotFoundException("missing", ["id=1"]);

        ExpectDefault(fallback, HttpStatusCode.NotFound, "Resource not found.");
        ExpectOverride(named, "missing user", HttpStatusCode.NotFound);
        detailed.ErrorMessages.ShouldContain("id=1");
    }

    [Fact]
    public void ForbiddenException_Should_Map403_When_Constructed()
    {
        var fallback = new ForbiddenException();
        var named = new ForbiddenException("no access");

        ExpectDefault(fallback, HttpStatusCode.Forbidden, "Unauthorized access.");
        ExpectOverride(named, "no access", HttpStatusCode.Forbidden);
    }

    [Fact]
    public void UnauthorizedException_Should_Map401_When_Constructed()
    {
        var fallback = new UnauthorizedException();
        var detailed = new UnauthorizedException("login failed", ["expired token"]);

        ExpectDefault(fallback, HttpStatusCode.Unauthorized, "Authentication failed.");
        detailed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        detailed.ErrorMessages.ShouldContain("expired token");
    }

    [Fact]
    public void DefaultCtors_Should_CarrySharedKeys_When_NoMessageGiven()
    {
        var denied = new ForbiddenException();
        var unauthenticated = new UnauthorizedException();

        denied.MessageKey.ShouldBe("Error.ForbiddenAccess");
        denied.ResourceSource.ShouldBeNull();
        unauthenticated.MessageKey.ShouldBe("Error.AuthenticationFailed");
        unauthenticated.ResourceSource.ShouldBeNull();
    }

    [Fact]
    public void Localized_Should_UseSharedCatalog_When_NoCatalogNamed()
    {
        var failure = new NotFoundException("gone");
        var localized = failure.Localized("Error.NotFound");

        localized.MessageKey.ShouldBe("Error.NotFound");
        localized.MessageArgs.ShouldBeEmpty();
        localized.ResourceSource.ShouldBeNull();
    }

    [Fact]
    public void Localized_Should_SetKeyArgsAndCatalog_When_ModuleCatalogNamed()
    {
        const string fallback = "Item 42 not found.";
        var failure = new NotFoundException(fallback);

        var localized = failure.Localized<ExceptionsTests>("Module.ItemNotFound", 42, "x");

        localized.ShouldBeSameAs(failure);
        localized.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        localized.MessageKey.ShouldBe("Module.ItemNotFound");
        localized.MessageArgs.ShouldBe(new object[] { 42, "x" });
        localized.ResourceSource.ShouldBe(typeof(ExceptionsTests));
        localized.Message.ShouldBe(fallback);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Localized_Should_Throw_When_KeyIsBlank(string key)
    {
        var failure = new NotFoundException("gone");
        void UseModuleCatalog() => failure.Localized<ExceptionsTests>(key);
        void UseSharedCatalog() => failure.Localized(key);

        Should.Throw<ArgumentException>(UseModuleCatalog);
        Should.Throw<ArgumentException>(UseSharedCatalog);
        failure.MessageKey.ShouldBeNull();
    }

    private static void ExpectDefault(CustomException failure, HttpStatusCode status, string fallback)
    {
        failure.StatusCode.ShouldBe(status);
        failure.Message.ShouldBe(fallback);
    }

    private static void ExpectOverride(CustomException failure, string supplied, HttpStatusCode status)
    {
        failure.Message.ShouldBe(supplied);
        failure.StatusCode.ShouldBe(status);
    }
}
