using System.Text;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class RequestUploadUrlGrantTests
{
    [Theory]
    [InlineData("dOcUmEnT", "file.exe.PdF", "image/png", 1L, DocumentLimit, "application/pdf")]
    [InlineData("DOCUMENT", "report.PDF", "text/plain", DocumentLimit, DocumentLimit, "application/pdf")]
    [InlineData("iMaGe", "photo.pdf.pNg", "application/pdf", ImageLimit, ImageLimit, "image/png")]
    public async Task ApprovedFinalExtensionControlsSigningAndPendingMetadata(
        string category, string fileName, string claimed, long declared, long limit, string expectedMedia)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { Category = category, FileName = fileName, ContentType = claimed, SizeBytes = declared };
        var response = await scope.DispatchAsync(request, Stop);
        var file = await scope.ReadPendingAsync(response);
        Assert.Equal("Ticket", file.OwnerType);
        Assert.Equal(Owner, file.OwnerId);
        Assert.Equal(Actor.ToString("D"), file.CreatedByUserId);
        Assert.Equal(Visibility.Private, file.Visibility);
        Assert.Equal(fileName, file.OriginalFileName);
        Assert.Equal(fileName, file.FileName);
        Assert.Equal(expectedMedia, file.ContentType);
        Assert.Equal(declared, file.SizeBytes);
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(declared);
        Assert.Single(scope.Storage.ReceivedCalls());
        await scope.Storage.Received(1).GenerateUploadUrlAsync(file.StorageKey, expectedMedia, limit,
            TimeSpan.FromMinutes(LifetimeMinutes), Stop);
    }

    [Fact]
    public async Task PublicPersonalFileRemainsStagedAndUnchargedUntilFinalization()
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with { OwnerType = "MyFiles", OwnerId = null, Visibility = Visibility.Public };
        var response = await scope.DispatchAsync(request, Stop);
        var file = await scope.ReadPendingAsync(response);
        Assert.Equal("MyFiles", file.OwnerType);
        Assert.Null(file.OwnerId);
        Assert.Equal(Visibility.Public, file.Visibility);
        Assert.Equal(Actor.ToString("D"), file.CreatedByUserId);
        scope.NoOwnerDecision();
        await scope.AssertPreviewOnlyAsync(request.SizeBytes);
        Assert.Single(scope.Storage.ReceivedCalls());
        await scope.Storage.Received(1).GenerateUploadUrlAsync(file.StorageKey, "application/pdf", DocumentLimit,
            TimeSpan.FromMinutes(LifetimeMinutes), Stop);
    }

    [Theory]
    [InlineData('a', 255)]
    [InlineData('\u0633', 506)]
    public async Task SingleSegmentOf255CodeUnitsKeepsItsFinalExtension(char letter, int originalBytes)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var name = new string(letter, 251) + ".PdF";
        Assert.Equal(255, name.Length);
        Assert.Equal(originalBytes, Encoding.UTF8.GetByteCount(name));
        var request = Sample with { FileName = name };
        Assert.Empty((await new RequestUploadUrlCommandValidator().ValidateAsync(request, Stop)).Errors);
        var response = await scope.DispatchAsync(request, Stop);
        var file = await scope.ReadPendingAsync(response);
        Assert.Equal(name, file.OriginalFileName);
        Assert.Equal(new string(letter == 'a' ? 'a' : '_', 251) + ".PdF", file.FileName);
        Assert.Equal(255, Encoding.UTF8.GetByteCount(file.FileName));
        Assert.Equal("application/pdf", file.ContentType);
        await scope.AssertPreviewOnlyAsync(request.SizeBytes);
        Assert.Single(scope.Storage.ReceivedCalls());
        await scope.Storage.Received(1).GenerateUploadUrlAsync(file.StorageKey, "application/pdf", DocumentLimit,
            TimeSpan.FromMinutes(LifetimeMinutes), Stop);
    }
}
