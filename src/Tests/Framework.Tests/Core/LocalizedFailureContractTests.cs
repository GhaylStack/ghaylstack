using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using Xunit;

namespace GhaylStack.Framework.Tests.Core.Compatibility;

public sealed class LocalizedFailureContractTests
{
    private const string Fallback = "Unable to read the entry.";

    [Fact]
    public void GenericFailureDefaultsRetainStatusAndNestedExceptionIdentity()
    {
        var cause = new InvalidOperationException("Entry unavailable.");
        var wrapped = new CustomException(message: Fallback, innerException: cause);
        var root = new CustomException();

        Assert.Equal("An error occurred.", root.Message);
        Assert.Null(root.InnerException);
        Assert.Equal(Fallback, new CustomException(message: Fallback).Message);
        Assert.Equal(Fallback, wrapped.Message);
        Assert.Same(cause, wrapped.InnerException);
        foreach (var error in new[] { root, wrapped })
        {
            Assert.Equal(HttpStatusCode.InternalServerError, error.StatusCode);
            Assert.Empty(error.ErrorMessages);
            AssertNoMetadata(error);
        }
    }

    [Fact]
    public void EveryStatusOverloadPreservesExplicitValuesAndDefaults()
    {
        var cause = new InvalidOperationException("Entry unavailable.");
        var detailsOnly = new CustomException(Fallback, errors: ["first", "second"]);
        var statusOnly = new CustomException(Fallback, errors: null, statusCode: HttpStatusCode.Conflict);
        var nested = new CustomException(Fallback, cause, errors: ["a"]);
        var nestedStatus = new CustomException(Fallback, cause, statusCode: HttpStatusCode.BadRequest);
        var complete = new CustomException(Fallback, cause, errors: ["a", "b"], statusCode: HttpStatusCode.Gone);

        Assert.Equal(HttpStatusCode.InternalServerError, detailsOnly.StatusCode);
        Assert.Equal(["first", "second"], detailsOnly.ErrorMessages);
        Assert.Equal(HttpStatusCode.Conflict, statusOnly.StatusCode);
        Assert.Empty(statusOnly.ErrorMessages);
        Assert.Equal(HttpStatusCode.InternalServerError, nested.StatusCode);
        Assert.Equal("a", Assert.Single(nested.ErrorMessages));
        Assert.Equal(HttpStatusCode.BadRequest, nestedStatus.StatusCode);
        Assert.Empty(nestedStatus.ErrorMessages);
        Assert.Equal(HttpStatusCode.Gone, complete.StatusCode);
        Assert.Equal(["a", "b"], complete.ErrorMessages);
        Assert.Same(cause, nested.InnerException);
        Assert.Same(cause, nestedStatus.InnerException);
        Assert.Same(cause, complete.InnerException);
    }

    [Fact]
    public void ErrorDetailsAreCapturedOnceInSourceOrderAndCannotBeEdited()
    {
        int iterations = 0;
        string changing = "original";
        IEnumerable<string> Details()
        {
            iterations++;
            yield return changing;
            yield return "repeated";
            yield return "repeated";
        }

        var failure = new CustomException(Fallback, errors: Details());
        Assert.Equal(1, iterations);
        changing = "after";
        Assert.Equal(["original", "repeated", "repeated"], failure.ErrorMessages);
        AssertReadOnly(failure.ErrorMessages, "unexpected");
        Assert.Equal("original", failure.ErrorMessages[0]);
        Assert.Equal(1, iterations);
    }

    [Fact]
    public void ReusingTheExceptionResetsCatalogAndArgumentsWithoutChangingDiagnostics()
    {
        var cause = new NotFoundException("Entry missing.");
        var failure = new ForbiddenException(Fallback, cause);
        object[] args = ["entry", 42];
        var localized = failure.Localized<SharedResources>(key: "Custom.Read", args: args);
        var firstArgs = localized.MessageArgs;
        args[0] = "changed";

        Assert.Same(failure, localized);
        Assert.IsType<ForbiddenException>(localized);
        Assert.Equal(typeof(SharedResources), localized.ResourceSource);
        Assert.Equal("Custom.Read", localized.MessageKey);
        Assert.Equal(["entry", 42], firstArgs);
        AssertReadOnly(firstArgs, "unexpected");

        Assert.Same(failure, localized.Localized("Shared.Read", 9));
        Assert.Null(failure.ResourceSource);
        Assert.Equal("Shared.Read", failure.MessageKey);
        Assert.Equal(9, Assert.Single(failure.MessageArgs));
        Assert.Equal(["entry", 42], firstArgs);
        Assert.Equal(Fallback, failure.Message);
        Assert.Same(cause, failure.InnerException);
        Assert.Equal(HttpStatusCode.Forbidden, failure.StatusCode);
        Assert.Empty(failure.Localized("Shared.NoArgs").MessageArgs);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("\u2007\t")]
    public void InvalidLocalizationKeyLeavesPreviousCatalogAndArgumentsIntact(string? invalid)
    {
        var failure = new CustomException().Localized<SharedResources>("Previous", 1, "a");
        Assert.ThrowsAny<ArgumentException>(() => failure.Localized(invalid!, "after"));
        Assert.ThrowsAny<ArgumentException>(() => failure.Localized<string>(invalid!, 9));
        Assert.Equal("Previous", failure.MessageKey);
        Assert.Equal(typeof(SharedResources), failure.ResourceSource);
        Assert.Equal([1, "a"], failure.MessageArgs);
    }

    [Fact]
    public void NullArgumentArrayCannotReplacePriorMetadata()
    {
        var failure = new CustomException().Localized("Previous", "a");
        Assert.Throws<ArgumentNullException>("args", () => failure.Localized<SharedResources>("After", args: null!));
        Assert.Throws<ArgumentNullException>("args", () => failure.Localized("After", args: null!));
        Assert.Equal("Previous", failure.MessageKey);
        Assert.Null(failure.ResourceSource);
        Assert.Equal("a", Assert.Single(failure.MessageArgs));
    }

    [Fact]
    public void BuiltInStatusFamiliesOnlyLocalizeTheirDefaultConstructors()
    {
        AssertFamily(
            new NotFoundException(), "Resource not found.", HttpStatusCode.NotFound, null,
            message => new NotFoundException(message),
            (message, errors) => new NotFoundException(message, errors),
            (message, cause) => new NotFoundException(message, cause));

        AssertFamily(
            new ForbiddenException(), "Unauthorized access.", HttpStatusCode.Forbidden, "Error.ForbiddenAccess",
            message => new ForbiddenException(message),
            (message, errors) => new ForbiddenException(message, errors),
            (message, cause) => new ForbiddenException(message, cause));

        AssertFamily(
            new UnauthorizedException(), "Authentication failed.", HttpStatusCode.Unauthorized, "Error.AuthenticationFailed",
            message => new UnauthorizedException(message),
            (message, errors) => new UnauthorizedException(message, errors),
            (message, cause) => new UnauthorizedException(message, cause));
    }

    [Fact]
    public void LocalizedBclErrorsRetainTheirFamilyMessageAndSource()
    {
        var cause = new InvalidOperationException("Missing record.");
        var missing = new LocalizedKeyNotFoundException(message: Fallback, innerException: cause)
        {
            MessageKey = "Record.Missing",
            MessageArgs = [24],
            ResourceSource = typeof(SharedResources)
        };
        var denied = new LocalizedUnauthorizedAccessException(message: Fallback, innerException: cause)
        {
            MessageKey = "Record.Denied",
            MessageArgs = ["abc"],
            ResourceSource = typeof(SharedResources)
        };

        Assert.IsAssignableFrom<KeyNotFoundException>(missing);
        Assert.IsAssignableFrom<UnauthorizedAccessException>(denied);
        Assert.Same(cause, missing.InnerException);
        Assert.Same(cause, denied.InnerException);
        Assert.Equal(Fallback, missing.Message);
        Assert.Equal(Fallback, denied.Message);
        Assert.Equal("Record.Missing", missing.MessageKey);
        Assert.Equal("Record.Denied", denied.MessageKey);
        Assert.Equal(24, Assert.Single(missing.MessageArgs));
        Assert.Equal("abc", Assert.Single(denied.MessageArgs));
        Assert.Equal(typeof(SharedResources), missing.ResourceSource);
        Assert.Equal(typeof(SharedResources), denied.ResourceSource);
    }

    [Fact]
    public void BclFallbackConstructorsHaveNoLocalizationMetadata()
    {
        var missing = new LocalizedKeyNotFoundException(Fallback);
        var denied = new LocalizedUnauthorizedAccessException(Fallback);

        Assert.Equal(Fallback, missing.Message);
        Assert.Equal(Fallback, denied.Message);
        AssertNoMetadata(missing);
        AssertNoMetadata(denied);
        AssertNoMetadata(new LocalizedKeyNotFoundException());
        AssertNoMetadata(new LocalizedUnauthorizedAccessException());
    }

    private static void AssertFamily(
        CustomException standard,
        string fallback,
        HttpStatusCode status,
        string? key,
        Func<string, CustomException> plain,
        Func<string, IEnumerable<string>, CustomException> detailed,
        Func<string, Exception, CustomException> nested)
    {
        Assert.Equal(fallback, standard.Message);
        Assert.Equal(status, standard.StatusCode);
        Assert.Equal(key, standard.MessageKey);
        Assert.Empty(standard.MessageArgs);
        Assert.Null(standard.ResourceSource);
        Assert.Empty(standard.ErrorMessages);

        var cause = new InvalidOperationException();
        var wrapped = nested(Fallback, cause);
        var withDetails = detailed(Fallback, ["a", "b"]);
        Assert.Same(cause, wrapped.InnerException);
        Assert.Equal(["a", "b"], withDetails.ErrorMessages);
        Assert.Throws<ArgumentNullException>("errors", () => detailed(Fallback, null!));

        foreach (var supplied in new[] { plain(Fallback), withDetails, wrapped })
        {
            Assert.Equal(Fallback, supplied.Message);
            Assert.Equal(status, supplied.StatusCode);
            AssertNoMetadata(supplied);
        }
    }

    private static void AssertNoMetadata(ILocalizableMessage failure)
    {
        Assert.Null(failure.MessageKey);
        Assert.Empty(failure.MessageArgs);
        Assert.Null(failure.ResourceSource);
    }

    private static void AssertReadOnly<T>(IReadOnlyList<T> original, T replacement)
    {
        if (original is IList<T> exposed)
        {
            Assert.True(exposed.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => exposed[0] = replacement);
        }

        if (original is System.Collections.ICollection legacy)
        {
            Assert.IsNotAssignableFrom<T[]>(legacy.SyncRoot);
        }
    }
}
