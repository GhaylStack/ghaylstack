using System.Net;
using FluentValidation;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Localization;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class RequestUploadUrlValidationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u2003")]
    public async Task ValidationCollectsMissingMetadataBeforeCallingTheHandler(string? missing)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with
        {
            OwnerType = missing!,
            FileName = missing!,
            ContentType = missing!,
            SizeBytes = 0,
            Category = missing!,
            Visibility = (Visibility)99
        };
        var error = await Assert.ThrowsAsync<ValidationException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(new[] { "OwnerType", "FileName", "ContentType", "SizeBytes", "Category", "Visibility" },
            error.Errors.Select(item => item.PropertyName));
        Assert.Equal(new[] { "NotEmptyValidator", "NotEmptyValidator", "NotEmptyValidator",
            "GreaterThanValidator", "NotEmptyValidator", "EnumValidator" },
            error.Errors.Select(item => item.ErrorCode));
        Assert.Empty(scope.Caller.ReceivedCalls());
        await scope.AssertBeforePolicyAsync();
    }

    [Fact]
    public async Task TextLimitsAreInclusiveAtValidationAndReportAllOverflowsTogether()
    {
        var validator = new RequestUploadUrlCommandValidator();
        var atLimit = Sample with
        {
            OwnerType = new string('o', 64),
            FileName = new string('a', 256) + ".PdF",
            ContentType = new string('m', 128)
        };
        Assert.Empty((await validator.ValidateAsync(atLimit, Stop)).Errors);
        var above = atLimit with
        {
            OwnerType = atLimit.OwnerType + "o",
            FileName = "a" + atLimit.FileName,
            ContentType = atLimit.ContentType + "m"
        };
        var errors = (await validator.ValidateAsync(above, Stop)).Errors;
        Assert.Equal(new[] { "OwnerType", "FileName", "ContentType" }, errors.Select(item => item.PropertyName));
        Assert.All(errors, item => Assert.Equal("MaximumLengthValidator", item.ErrorCode));
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-1L)]
    [InlineData(0L)]
    public async Task NonpositiveLengthCannotPassEitherEntryPoint(long bytes)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { SizeBytes = bytes };
        var invalid = await Assert.ThrowsAsync<ValidationException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal("SizeBytes", Assert.Single(invalid.Errors).PropertyName);
        Assert.Empty(scope.Caller.ReceivedCalls());
        var refused = await Assert.ThrowsAsync<CustomException>(() => scope.Handler.Handle(request, Stop).AsTask());
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Null(refused.MessageKey);
        Assert.Equal("Invalid upload metadata.", refused.Message);
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData("  Document", "draft.exe", DocumentLimit + 1, "Files.UnknownCategory")]
    [InlineData("Missing", "draft.exe", long.MaxValue, "Files.UnknownCategory")]
    [InlineData("dOcUmEnT", "draft.pdf.exe", DocumentLimit + 1, "Files.ExtensionNotAllowed")]
    [InlineData("dOcUmEnT", "draft", long.MaxValue, "Files.ExtensionNotAllowed")]
    [InlineData("dOcUmEnT", "draft.PDF.", DocumentLimit + 1, "Files.ExtensionNotAllowed")]
    [InlineData("dOcUmEnT", "draft.PDF ", DocumentLimit + 1, "Files.ExtensionNotAllowed")]
    [InlineData("dOcUmEnT", "draft.png", 1L, "Files.ExtensionNotAllowed")]
    [InlineData("dOcUmEnT", "draft.PdF", DocumentLimit + 1, "Files.FileExceedsMaxSize")]
    [InlineData("iMaGe", "draft.pNg", ImageLimit + 1, "Files.FileExceedsMaxSize")]
    public async Task CategoryThenFinalExtensionThenCapPrecedeAnyOwnerLookup(
        string category, string fileName, long size, string expected)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { OwnerType = "Unregistered", Category = category, FileName = fileName, SizeBytes = size };
        var error = await Assert.ThrowsAsync<CustomException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal(expected, error.MessageKey);
        Assert.Equal(typeof(FilesResources), error.ResourceSource);
        object[] arguments = expected switch
        {
            "Files.UnknownCategory" => [category],
            "Files.ExtensionNotAllowed" => [Path.GetExtension(fileName), category],
            _ => [category == "iMaGe" ? ImageLimit : DocumentLimit, category]
        };
        Assert.Equal(arguments, error.MessageArgs);
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData("Missing", "file.exe", DocumentLimit + 1, "Files.UnknownCategory")]
    [InlineData("Document", "file.pdf.exe", DocumentLimit + 1, "Files.ExtensionNotAllowed")]
    [InlineData("Document", "file.pdf", DocumentLimit + 1, "Files.FileExceedsMaxSize")]
    [InlineData("Document", "file.pdf", DocumentLimit, null)]
    public async Task MissingMediaLabelStopsValidationButDirectChecksRunInCategoryOrder(
        string category, string name, long size, string? directKey)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { ContentType = " ", Category = category, FileName = name, SizeBytes = size };
        var invalid = await Assert.ThrowsAsync<ValidationException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal("ContentType", Assert.Single(invalid.Errors).PropertyName);
        Assert.Empty(scope.Caller.ReceivedCalls());
        var direct = await Assert.ThrowsAsync<CustomException>(() => scope.Handler.Handle(request, Stop).AsTask());
        Assert.Equal(HttpStatusCode.BadRequest, direct.StatusCode);
        Assert.Equal(directKey, direct.MessageKey);
        if (directKey is null)
            Assert.Equal("Invalid upload metadata.", direct.Message);
        await scope.AssertBeforePolicyAsync();
    }
}
