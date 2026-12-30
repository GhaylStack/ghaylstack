using System.Text.Json;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using Integration.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Integration.Tests.Tests.Auditing;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class AuditWireContractTests(GhaylWebApplicationFactory factory)
{
    [Fact]
    public async Task ActivityDetailExposesTheOriginalV1Tokens()
    {
        using var client = await new AuthHelper(factory).CreateRootAdminClientAsync().ConfigureAwait(false);
        var record = await AuditTestHelper.GenerateActivityAuditAsync(client).ConfigureAwait(false);
        using var response = await client.GetAsync($"{TestConstants.AuditsBasePath}/{record.Id}").ConfigureAwait(false);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
        var detail = body.RootElement;
        detail.GetProperty("id").GetGuid().ShouldBe(record.Id);
        detail.GetProperty("eventType").GetString().ShouldBe("Activity");
        detail.GetProperty("tags").GetString().ShouldBe(record.Tags.ToString());
    }

    [Theory]
    [InlineData(0, "\"None\"")]
    [InlineData(1, "\"PiiMasked\"")]
    [InlineData(65, "\"PiiMasked, Authorization\"")]
    [InlineData(128, "128")]
    public void V1SummaryPreservesTheWireTypeForEveryKindOfMask(int mask, string token)
    {
        var options = factory.Services.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;
        var summary = new AuditSummaryDto { Tags = (AuditTag)mask };
        var json = JsonSerializer.SerializeToElement(summary, options);
        json.GetProperty("tags").GetRawText().ShouldBe(token);
    }

    [Fact]
    public void HttpOptionsAreSeparateFromTheStandaloneTypeConverters()
    {
        var options = factory.Services.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;
        JsonSerializer.Serialize(BodyCapture.Both, options).ShouldBe("\"Both\"");
        JsonSerializer.Serialize(BodyCapture.Both).ShouldBe("3");
        JsonSerializer.Serialize(AuditTag.PiiMasked | AuditTag.Authorization).ShouldBe("65");
    }
}
