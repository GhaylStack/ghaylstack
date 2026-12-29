using System.Security.Cryptography;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;

namespace Integration.Tests.Tests.Files;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class RequestAndFinalizeUploadTests
{
    private const string FilesBasePath = "/api/v1/files";
    private readonly AuthHelper _auth;
    private readonly GhaylWebApplicationFactory _factory;

    public RequestAndFinalizeUploadTests(GhaylWebApplicationFactory factory)
    {
        _factory = factory;
        _auth = new AuthHelper(factory);
    }

    [Fact]
    public async Task UploadUrl_Then_Finalize_Should_TransitionToAvailable()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        byte[] bytes = new byte[1024];
        RandomNumberGenerator.Fill(bytes);

        var presigned = await RequestPresignedUploadAsync(client, "doc.pdf", "application/pdf", bytes.Length, "Document");

        // PUT the bytes to RustFS using the presigned URL.
        using var raw = new HttpClient();
        using var put = new HttpRequestMessage(HttpMethod.Put, presigned.UploadUrl)
        {
            Content = new ByteArrayContent(bytes)
            {
                Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") }
            }
        };
        put.BindPendingUpload(presigned);
        using var putResp = await raw.SendAsync(put);
        putResp.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var finalize = await client.PostAsync($"{FilesBasePath}/{presigned.FileAssetId}/finalize", null);
        finalize.StatusCode.ShouldBe(HttpStatusCode.OK);

        var dto = await finalize.DeserializeAsync<FileAssetDto>();
        dto.ShouldNotBeNull();
        dto.Id.ShouldBe(presigned.FileAssetId);
        dto.Status.ShouldBe(FileAssetStatus.Available);
        dto.SizeBytes.ShouldBe(bytes.Length);
        dto.OriginalFileName.ShouldBe("doc.pdf");
        dto.ContentType.ShouldBe("application/pdf");
    }

    [Fact]
    public async Task Managed_upload_requires_the_signed_condition_and_never_allows_replacing_the_final_bytes()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var original = RandomNumberGenerator.GetBytes(512);
        var other = RandomNumberGenerator.GetBytes(original.Length);
        var upload = await RequestPresignedUploadAsync(client, "once.pdf", "application/pdf", original.Length, "Document");
        using var raw = new HttpClient();
        var denied = await WriteAsync(other, false);
        denied.ShouldBeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.Forbidden);
        (await WriteAsync(original, true)).ShouldBe(HttpStatusCode.OK);
        (await WriteAsync(other, true)).ShouldBe(HttpStatusCode.PreconditionFailed);

        using var finalize = await client.PostAsync($"{FilesBasePath}/{upload.FileAssetId}/finalize", null);
        finalize.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await WriteAsync(other, true)).ShouldBe(HttpStatusCode.PreconditionFailed);

        using var response = await client.GetAsync($"{FilesBasePath}/{upload.FileAssetId}/url");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var grant = await response.DeserializeAsync<PresignedDownloadResponse>();
        StorageFlowTests.AssertGatewayUrl(grant);
        using var reader = _factory.CreateClient();
        using var download = await reader.GetAsync(grant.Url);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync()).ShouldBe(original);

        async Task<HttpStatusCode> WriteAsync(byte[] bytes, bool bind)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl)
            {
                Content = new ByteArrayContent(bytes)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            if (bind)
            {
                request.BindPendingUpload(upload);
            }

            using var result = await raw.SendAsync(request);
            return result.StatusCode;
        }
    }

    [Fact]
    public async Task GetMetadata_Should_Return_FileAsset_After_Finalize()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var id = await UploadAndFinalizeAsync(client, "report.pdf", "application/pdf", 512, "Document");

        using var response = await client.GetAsync($"{FilesBasePath}/{id}");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var dto = await response.DeserializeAsync<FileAssetDto>();
        dto.Id.ShouldBe(id);
        dto.Status.ShouldBe(FileAssetStatus.Available);
    }

    [Fact]
    public async Task GetDownloadUrl_Should_Issue_Presigned_Get_Url_For_Available_File()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var id = await UploadAndFinalizeAsync(client, "download.pdf", "application/pdf", 256, "Document");

        using var response = await client.GetAsync($"{FilesBasePath}/{id}/url");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var download = await response.DeserializeAsync<PresignedDownloadResponse>();
        download.Url.ShouldNotBeNull();
        StorageFlowTests.AssertGatewayUrl(download);
    }

    [Fact]
    public async Task ListMyFiles_Should_Include_Finalized_File()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var id = await UploadAndFinalizeAsync(client, "mine.pdf", "application/pdf", 128, "Document");

        using var response = await client.GetAsync($"{FilesBasePath}/mine?page=1&pageSize=50");
        var list = await response.DeserializeAsync<IReadOnlyList<FileAssetDto>>();
        list.ShouldNotBeNull();
        list.ShouldContain(f => f.Id == id);
    }

    private static async Task<PresignedUploadResponse> RequestPresignedUploadAsync(
        HttpClient client,
        string fileName,
        string contentType,
        long sizeBytes,
        string category,
        string ownerType = "MyFiles",
        int visibility = 1)
    {
        using var response = await client.PostAsJsonAsync($"{FilesBasePath}/upload-url", new
        {
            ownerType,
            ownerId = (Guid?)null,
            fileName,
            contentType,
            sizeBytes,
            visibility,
            category
        });
        if (response.StatusCode != HttpStatusCode.OK)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException($"upload-url failed: {response.StatusCode}\n{body}");
        }

        var presigned = await response.DeserializeAsync<PresignedUploadResponse>();
        presigned.ShouldNotBeNull();
        return presigned;
    }

    private static async Task<Guid> UploadAndFinalizeAsync(
        HttpClient client,
        string fileName,
        string contentType,
        int sizeBytes,
        string category)
    {
        byte[] bytes = new byte[sizeBytes];
        RandomNumberGenerator.Fill(bytes);

        var presigned = await RequestPresignedUploadAsync(client, fileName, contentType, sizeBytes, category);

        using var raw = new HttpClient();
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

        using var finalize = await client.PostAsync($"{FilesBasePath}/{presigned.FileAssetId}/finalize", null);
        finalize.EnsureSuccessStatusCode();
        return presigned.FileAssetId;
    }
}
