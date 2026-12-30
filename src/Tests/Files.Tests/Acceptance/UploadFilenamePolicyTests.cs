using System.Net;
using System.Text;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class UploadFilenamePolicyTests
{
    [Theory]
    [InlineData(257, "Budget 50% (Q4) #2", ".PdF", "dOcUmEnT", "application/pdf", DocumentLimit)]
    [InlineData(258, "\u062a\u0642\u0631\u064a\u0631 \u200f2026", ".PdF", "Document", "application/pdf", DocumentLimit)]
    [InlineData(259, "Cafe\u0301 \U0001F4C4", ".pNg", "iMaGe", "image/png", ImageLimit)]
    public async Task LongDisplayNamesRetainTheirExactTextAndApprovedMedia(
        int units, string label, string extension, string category, string media, long maximum)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(extension);
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var name = label.PadRight(units - extension.Length, 'x') + extension;
        Assert.Equal(units, name.Length);
        var request = Sample with { FileName = name, Category = category, ContentType = "text/plain" };
        var response = await scope.DispatchAsync(request, Stop);
        var row = await scope.ReadPendingAsync(response);

        Assert.Equal(name, row.OriginalFileName);
        Assert.Equal(extension, Path.GetExtension(row.FileName));
        Assert.Equal(media, row.ContentType);
        Assert.Equal("Ticket", row.OwnerType);
        Assert.Equal(Owner, row.OwnerId);
        Assert.Equal(Actor.ToString("D"), row.CreatedByUserId);
        Assert.Equal(Visibility.Private, row.Visibility);
        Assert.DoesNotContain(label, row.StorageKey, StringComparison.Ordinal);
        Assert.True(ManagedUploadKeys.IsPending(row.StorageKey, Tenant, maximum));
        Assert.False(ManagedUploadKeys.IsPending(row.StorageKey, OtherTenant, maximum));
        Assert.False(ManagedUploadKeys.IsPending(row.StorageKey, Tenant, maximum + 1));
        Assert.All(row.StorageKey.Split('/'), part =>
        {
            Assert.InRange(part.Length, 1, 255);
            Assert.InRange(Encoding.UTF8.GetByteCount(part), 1, 255);
        });
        await scope.Ticket.Received(1).CanAttachAsync(Owner, Actor.ToString("D"), Stop);
        await scope.AssertPreviewOnlyAsync(request.SizeBytes);
        Assert.Single(scope.Storage.ReceivedCalls());
        await scope.Storage.Received(1).GenerateUploadUrlAsync(row.StorageKey, media, maximum,
            TimeSpan.FromMinutes(LifetimeMinutes), Stop);
    }

    [Theory]
    [InlineData('/')]
    [InlineData('\\')]
    [InlineData(':')]
    [InlineData('\t')]
    [InlineData('\u0085')]
    public async Task AnOverflowLabelWithASeparatorOrControlCannotBecomeASignedLeaf(char separator)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var name = "draft" + separator + new string('a', 250) + ".PdF";
        Assert.Equal(260, name.Length);
        var request = Sample with { FileName = name };
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Error.ForbiddenAccess", error.MessageKey);
        Assert.DoesNotContain("draft", error.Message, StringComparison.Ordinal);
        await scope.AssertPreviewOnlyAsync(request.SizeBytes);
        await scope.AssertNoGrantAsync();
    }

    [Theory]
    [InlineData(".pNg")]
    [InlineData(".PdF ")]
    [InlineData(".PdF.")]
    public async Task OverflowDoesNotReassignTheCategoryOrRepairADisallowedEnding(string ending)
    {
        ArgumentNullException.ThrowIfNull(ending);
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var name = new string('a', 260 - ending.Length) + ending;
        var request = Sample with { FileName = name };
        var error = await Assert.ThrowsAsync<CustomException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Files.ExtensionNotAllowed", error.MessageKey);
        await scope.AssertBeforePolicyAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOverflowTicketStillRequiresPrivateVisibilityAndAnAuthorizedOwner(bool publish)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var request = Sample with
        {
            FileName = new string('x', 256) + ".PdF",
            OwnerId = publish ? Owner : Actor,
            Visibility = publish ? Visibility.Public : Visibility.Private
        };
        var error = await Assert.ThrowsAsync<ForbiddenException>(() => scope.DispatchAsync(request, Stop));
        Assert.Equal("Files.NotAllowedToAttach", error.MessageKey);
        Assert.Empty(scope.Quota.ReceivedCalls());
        await scope.AssertNoGrantAsync();
    }
}
