using System.Security.Cryptography;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;

namespace Integration.Tests.Tests.Files;

/// <summary>
/// Exercise real signed PUTs against RustFS, then issue and redeem first-party downloads.
/// The reader uses an independent client with no session cookie or bearer header.
/// </summary>
[Collection(GhaylCollectionDefinition.Name)]
public sealed class StorageFlowTests
{
    private const string FilesBasePath = "/api/v1/files";
    private readonly AuthHelper _auth;
    private readonly GhaylWebApplicationFactory _factory;

    public StorageFlowTests(GhaylWebApplicationFactory factory)
    {
        _factory = factory;
        _auth = new AuthHelper(factory);
    }

    #region Happy Path

    [Fact]
    public async Task DownloadUrl_Should_RoundTrip_The_Exact_Bytes_That_Were_Uploaded()
    {
        // Arrange — upload known bytes through the presigned PUT, then finalize.
        using var client = await _auth.CreateRootAdminClientAsync();
        byte[] bytes = new byte[2048];
        RandomNumberGenerator.Fill(bytes);
        var id = await UploadAndFinalizeAsync(client, "roundtrip.pdf", "application/pdf", bytes);

        // Redeem through the host so the current authorization decision is exercised.
        using var urlResp = await client.GetAsync($"{FilesBasePath}/{id}/url");
        urlResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var download = await urlResp.DeserializeAsync<PresignedDownloadResponse>();

        AssertGatewayUrl(download);
        using var raw = _factory.CreateClient();
        using var getResp = await raw.GetAsync(download.Url);

        // Assert — the bytes match exactly (presigned GET serves what the presigned PUT stored).
        getResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var fetched = await getResp.Content.ReadAsByteArrayAsync();
        fetched.ShouldBe(bytes);
    }

    [Fact]
    public async Task DownloadUrl_Should_Request_Attachment_Disposition_With_Original_Filename_By_Default()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var id = await UploadAndFinalizeAsync(client, "report-final.pdf", "application/pdf", RandomBytes(512));

        // The default response must include the original name as an attachment.
        using var urlResp = await client.GetAsync($"{FilesBasePath}/{id}/url");
        var download = await urlResp.DeserializeAsync<PresignedDownloadResponse>();

        AssertGatewayUrl(download);
        using var raw = _factory.CreateClient();
        using var getResp = await raw.GetAsync(download.Url);
        getResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        var disposition = getResp.Content.Headers.ContentDisposition;
        disposition.ShouldNotBeNull();
        disposition.DispositionType.ShouldBe("attachment");
        // The original filename is echoed back so the browser surfaces it instead of the storage key.
        disposition.FileName!.Trim('"').ShouldBe("report-final.pdf");
    }

    [Fact]
    public async Task DownloadUrl_Should_Request_Inline_Disposition_When_Inline_True()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var id = await UploadAndFinalizeAsync(client, "preview.pdf", "application/pdf", RandomBytes(512));

        using var urlResp = await client.GetAsync($"{FilesBasePath}/{id}/url?inline=true");
        urlResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        var download = await urlResp.DeserializeAsync<PresignedDownloadResponse>();

        AssertGatewayUrl(download);
        using var raw = _factory.CreateClient();
        using var getResp = await raw.GetAsync(download.Url);
        getResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        var disposition = getResp.Content.Headers.ContentDisposition;
        disposition.ShouldNotBeNull();
        disposition.DispositionType.ShouldBe("inline");
    }

    [Fact]
    public async Task RedeemingAFileGrantRequiresTheCurrentVisibilityRevision()
    {
        using var owner = await _auth.CreateRootAdminClientAsync();
        var data = RandomBytes(200);
        var id = await UploadAndFinalizeAsync(owner, "visibility.pdf", "application/pdf", data);
        using var reader = _factory.CreateClient();
        var first = await GetTicketAsync(owner, id);
        (await reader.GetByteArrayAsync(first)).ShouldBe(data);
        foreach (var visibility in new[] { 0, 1 })
        {
            using var moved = await owner.PatchAsJsonAsync($"{FilesBasePath}/{id}/visibility", new { visibility });
            moved.StatusCode.ShouldBe(HttpStatusCode.OK);
            await RejectedAsync(reader, first);
            var current = await GetTicketAsync(owner, id);
            (await reader.GetByteArrayAsync(current)).ShouldBe(data);
        }
    }

    [Fact]
    public async Task RestoringAFileDoesNotReviveGrantsFromBeforeDeletion()
    {
        using var owner = await _auth.CreateRootAdminClientAsync();
        var data = RandomBytes(320);
        var id = await UploadAndFinalizeAsync(owner, "restore.pdf", "application/pdf", data);
        using var reader = _factory.CreateClient();
        var original = await GetTicketAsync(owner, id);
        (await reader.GetByteArrayAsync(original)).ShouldBe(data);
        using var deleted = await owner.DeleteAsync($"{FilesBasePath}/{id}");
        deleted.EnsureSuccessStatusCode();
        await RejectedAsync(reader, original);
        using var restored = await owner.PostAsync($"{FilesBasePath}/{id}/restore", null);
        restored.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await RejectedAsync(reader, original);
        (await reader.GetByteArrayAsync(await GetTicketAsync(owner, id))).ShouldBe(data);
    }

    [Fact]
    public async Task StandaloneDownloadEnforcesRangeHeadPrivacyAndSingleGrantBinding()
    {
        using var owner = await _auth.CreateRootAdminClientAsync();
        var data = RandomBytes(173);
        var id = await UploadAndFinalizeAsync(owner, "read.pdf", "application/pdf", data);
        using var reader = _factory.CreateClient();
        var url = await GetTicketAsync(owner, id);
        using (var request = new HttpRequestMessage(HttpMethod.Head, url))
        using (var head = await reader.SendAsync(request))
        {
            head.StatusCode.ShouldBe(HttpStatusCode.OK);
            head.Content.Headers.ContentLength.ShouldBe((long)data.Length);
            (await head.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
            PrivateResponse(head);
        }

        using (var request = new HttpRequestMessage(HttpMethod.Get, url))
        {
            request.Headers.Range = new RangeHeaderValue(7, 22);
            using var range = await reader.SendAsync(request);
            range.StatusCode.ShouldBe(HttpStatusCode.PartialContent);
            range.Content.Headers.ContentRange!.ToString().ShouldBe("bytes 7-22/173");
            (await range.Content.ReadAsByteArrayAsync()).ShouldBe(data[7..23]);
            PrivateResponse(range);
        }

        await RejectedAsync(reader, new Uri(url.AbsoluteUri + "&grant=second"));
        await RejectedAsync(reader, new Uri(url.AbsoluteUri + "x"));
        await RejectedAsync(reader, new Uri(url.GetLeftPart(UriPartial.Path)));
        reader.DefaultRequestHeaders.Add("tenant", "different-tenant");
        await RejectedAsync(reader, url);
        reader.DefaultRequestHeaders.Remove("tenant");
        (await reader.GetByteArrayAsync(url)).ShouldBe(data);
    }

    private static async Task<Uri> GetTicketAsync(HttpClient owner, Guid id)
    {
        using var issued = await owner.GetAsync($"{FilesBasePath}/{id}/url");
        issued.StatusCode.ShouldBe(HttpStatusCode.OK);
        var ticket = await issued.DeserializeAsync<PresignedDownloadResponse>();
        AssertGatewayUrl(ticket);
        return ticket.Url;
    }

    internal static void AssertGatewayUrl(PresignedDownloadResponse ticket)
    {
        // Avoid embedding a live capability in assertion or test runner output.
        var url = ticket.Url;
        url.IsAbsoluteUri.ShouldBeTrue();
        url.Scheme.ShouldBe("https");
        url.Authority.ShouldBe("localhost");
        url.AbsolutePath.ShouldBe("/_ghayl/file");
        url.Query.StartsWith("?grant=", StringComparison.Ordinal).ShouldBeTrue();
        (url.Query.Length > 7 && !url.Query.Contains('&')).ShouldBeTrue();
        (ticket.ExpiresAt > DateTimeOffset.UtcNow).ShouldBeTrue();
    }

    private static async Task RejectedAsync(HttpClient reader, Uri url)
    {
        using var response = await reader.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBeEmpty();
        response.Content.Headers.ContentDisposition.ShouldBeNull();
        PrivateResponse(response);
    }

    private static void PrivateResponse(HttpResponseMessage response)
    {
        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
        response.Headers.CacheControl.Private.ShouldBeTrue();
        response.Headers.GetValues("Referrer-Policy").Single().ShouldBe("no-referrer");
        response.Headers.ETag.ShouldBeNull();
        response.Headers.Location.ShouldBeNull();
    }

    #endregion

    // ─── helpers ─────────────────────────────────────────────────────

    private static byte[] RandomBytes(int size)
    {
        byte[] bytes = new byte[size];
        RandomNumberGenerator.Fill(bytes);
        return bytes;
    }

    private static async Task<Guid> UploadAndFinalizeAsync(
        HttpClient client, string fileName, string contentType, byte[] bytes)
    {
        using var response = await client.PostAsJsonAsync($"{FilesBasePath}/upload-url", new
        {
            ownerType = "MyFiles",
            ownerId = (Guid?)null,
            fileName,
            contentType,
            sizeBytes = bytes.Length,
            visibility = 1,
            category = "Document",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var presigned = await response.DeserializeAsync<PresignedUploadResponse>();

#if GHAYL_SEALED_FIXTURE
        using var raw = GhaylStack.Tests.Fresh.SealedFixture.IsolatedUpload(presigned.UploadUrl, presigned.FileAssetId);
#else
        using var raw = new HttpClient();
#endif
        using var put = new HttpRequestMessage(HttpMethod.Put, presigned.UploadUrl)
        {
            Content = new ByteArrayContent(bytes)
            {
                Headers = { ContentType = new MediaTypeHeaderValue(contentType) }
            }
        };
        put.BindPendingUpload(presigned);
        using var putResp = await raw.SendAsync(put);
        putResp.EnsureSuccessStatusCode();
#if GHAYL_SEALED_FIXTURE
        await GhaylStack.Tests.Fresh.SealedFixture.RequirePrivateObjectAsync(
            presigned.UploadUrl, presigned.FileAssetId, TestContext.Current.CancellationToken);
#endif

        using var finalize = await client.PostAsync($"{FilesBasePath}/{presigned.FileAssetId}/finalize", null);
        finalize.EnsureSuccessStatusCode();
        return presigned.FileAssetId;
    }
}
