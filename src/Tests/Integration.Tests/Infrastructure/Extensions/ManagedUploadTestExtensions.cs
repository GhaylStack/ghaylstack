using GhaylStack.Modules.Files.Contracts.v1.DTOs;

namespace Integration.Tests.Infrastructure.Extensions;

internal static class ManagedUploadTestExtensions
{
    internal static void BindPendingUpload(this HttpRequestMessage request, PresignedUploadResponse grant)
    {
        // Never print the signed URL, including in a failing assertion.
        (request.Method == HttpMethod.Put && request.RequestUri == grant.UploadUrl).ShouldBeTrue();
        grant.UploadUrl.AbsolutePath.ShouldContain("/staging/tenants/");
        var required = new Dictionary<string, string>(grant.RequiredHeaders, StringComparer.OrdinalIgnoreCase);
        required.Count.ShouldBe(2);
        required["Content-Type"].ShouldBe(request.Content?.Headers.ContentType?.MediaType);
        required["If-None-Match"].ShouldBe("*");
        request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
    }
}
