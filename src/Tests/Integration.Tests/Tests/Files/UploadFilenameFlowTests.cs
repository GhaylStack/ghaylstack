using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;

namespace Integration.Tests.Tests.Files;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class UploadFilenameFlowTests(GhaylWebApplicationFactory factory)
{
    private const string FilesPath = "/api/v1/files";
    private const string Media = "application/pdf";
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private static byte[] Body => "%PDF-1.7\n% filename acceptance\n%%EOF\n"u8.ToArray();

    [Theory]
    [InlineData('a', 255)]
    [InlineData('\u0633', 255)]
    [InlineData('a', 256)]
    [InlineData('\u0633', 256)]
    [InlineData('a', 260)]
    [InlineData('\u0633', 260)]
    public async Task ManagedUploadPreservesMetadataAndBytesAcrossVisibilityChanges(char letter, int units)
    {
        using var owner = await new AuthHelper(factory).CreateRootAdminClientAsync(Stop);
        var name = new string(letter, units - 4) + ".PdF";
        using var requested = await RequestAsync(owner, name);
        Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var upload = await requested.DeserializeAsync<PresignedUploadResponse>(Stop);
        var leaf = Path.GetFileName(upload.UploadUrl.AbsolutePath);
        Assert.InRange(leaf.Length, 4, 255);
        Assert.True(leaf.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'));
        Assert.Equal(".PdF", Path.GetExtension(leaf));
        if (units == 255)
            Assert.Equal(new string(letter == 'a' ? 'a' : '_', 251) + ".PdF", leaf);

        using var writer = new HttpClient();
        using var put = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl)
        {
            Content = new ByteArrayContent(Body)
            {
                Headers = { ContentType = new MediaTypeHeaderValue(Media) }
            }
        };
        put.BindPendingUpload(upload);
        using var stored = await writer.SendAsync(put, Stop);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);

        var path = $"{FilesPath}/{upload.FileAssetId}";
        using var completed = await owner.PostAsync(path + "/finalize", null, Stop);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        var dto = await completed.DeserializeAsync<FileAssetDto>(Stop);
        Assert.Equal(upload.FileAssetId, dto.Id);
        Assert.Equal(name, dto.OriginalFileName);
        Assert.Equal(FileAssetStatus.Available, dto.Status);
        Assert.Equal((int)ScanStatus.Clean, dto.ScanStatus);
        Assert.Equal(Media, dto.ContentType);
        Assert.Equal(Body.LongLength, dto.SizeBytes);
        Assert.Null(dto.PublicUrl);

        using var metadata = await owner.GetAsync(path, Stop);
        Assert.Equal(name, (await metadata.DeserializeAsync<FileAssetDto>(Stop)).OriginalFileName);
        using var reader = factory.CreateClient();
        var ticket = await DownloadAsync(owner, reader, path, units == 255 ? name : leaf);
        foreach (var visibility in new[] { Visibility.Public, Visibility.Private })
        {
            using var move = await owner.PatchAsJsonAsync(path + "/visibility", new { visibility }, Stop);
            Assert.Equal(HttpStatusCode.OK, move.StatusCode);
            var moved = await move.DeserializeAsync<FileAssetDto>(Stop);
            Assert.Equal(name, moved.OriginalFileName);
            Assert.Equal(visibility, moved.Visibility);
            await DeniedAsync(reader, ticket);
            ticket = await DownloadAsync(owner, reader, path, units == 255 ? name : leaf);
        }

        using var deleted = await owner.DeleteAsync(path, Stop);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await DeniedAsync(reader, ticket);
        using var missing = await owner.GetAsync(path + "/url", Stop);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Theory]
    [InlineData('a')]
    [InlineData('\u0633')]
    public async Task Above260UnitsReturnsBadRequest(char letter)
    {
        using var owner = await new AuthHelper(factory).CreateRootAdminClientAsync(Stop);
        using var requested = await RequestAsync(owner, new string(letter, 257) + ".PdF");
        Assert.Equal(HttpStatusCode.BadRequest, requested.StatusCode);
    }

    private static Task<HttpResponseMessage> RequestAsync(HttpClient client, string fileName) =>
        client.PostAsJsonAsync(FilesPath + "/upload-url", new
        {
            ownerType = "MyFiles",
            ownerId = (Guid?)null,
            fileName,
            contentType = Media,
            sizeBytes = Body.Length,
            visibility = Visibility.Private,
            category = "Document"
        }, Stop);

    private static async Task<Uri> DownloadAsync(HttpClient owner, HttpClient reader, string path, string headerName)
    {
        using var response = await owner.GetAsync(path + "/url", Stop);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ticket = await response.DeserializeAsync<PresignedDownloadResponse>(Stop);
        StorageFlowTests.AssertGatewayUrl(ticket);
        using var fetched = await reader.GetAsync(ticket.Url, Stop);
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        Assert.Equal(Body, await fetched.Content.ReadAsByteArrayAsync(Stop));
        var disposition = fetched.Content.Headers.ContentDisposition;
        Assert.NotNull(disposition);
        Assert.Equal("attachment", disposition.DispositionType);
        Assert.Equal(headerName, disposition.FileNameStar);
        return ticket.Url;
    }

    private static async Task DeniedAsync(HttpClient reader, Uri previous)
    {
        using var response = await reader.GetAsync(previous, Stop);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentDisposition);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Stop));
    }
}
