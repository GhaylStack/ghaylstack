using System.Net;
using System.Text;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

// Separate diagnostic hypothesis: an otherwise valid single filename accepted by the
// command validator can be uploaded through its advertised 260-code-unit boundary.
public sealed class RequestUploadUrlFilenameLimitDiagnostics
{
    [Theory]
    [InlineData('a', 256, 256)]
    [InlineData('a', 260, 260)]
    [InlineData('\u0633', 256, 508)]
    [InlineData('\u0633', 260, 516)]
    public async Task AcceptedSingleSegmentShouldRetainItsExtensionAndReceiveAGrant(
        char letter, int units, int originalBytes)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var name = new string(letter, units - 4) + ".PdF";
        Assert.Equal(units, name.Length);
        Assert.Equal(originalBytes, Encoding.UTF8.GetByteCount(name));
        var request = Sample with { FileName = name };
        Assert.Empty((await new RequestUploadUrlCommandValidator().ValidateAsync(request, Stop)).Errors);

        try
        {
            var response = await scope.DispatchAsync(request, Stop);
            var file = await scope.ReadPendingAsync(response);
            Assert.Equal(name, file.OriginalFileName);
            Assert.Equal(".PdF", Path.GetExtension(file.FileName));
            Assert.Equal("application/pdf", file.ContentType);
            await scope.AssertPreviewOnlyAsync(request.SizeBytes);
            Assert.Single(scope.Storage.ReceivedCalls());
            await scope.Storage.Received(1).GenerateUploadUrlAsync(file.StorageKey, "application/pdf", DocumentLimit,
                TimeSpan.FromMinutes(LifetimeMinutes), Stop);
        }
        catch (ForbiddenException refusal)
        {
            Assert.Equal(HttpStatusCode.Forbidden, refusal.StatusCode);
            Assert.Equal("Error.ForbiddenAccess", refusal.MessageKey);
            await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
            await scope.AssertPreviewOnlyAsync(request.SizeBytes);
            await scope.AssertNoGrantAsync();
            throw;
        }
    }
}
