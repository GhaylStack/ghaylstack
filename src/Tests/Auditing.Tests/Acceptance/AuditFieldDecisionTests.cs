using System.Collections.Generic;
using System.Text.Json.Nodes;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using Xunit;

namespace GhaylStack.Tests.Auditing.Acceptance;

public sealed class AuditFieldDecisionTests
{
    [Theory]
    [InlineData("shopPINGCart")]
    [InlineData("tenantApIKeyId")]
    [InlineData("old_AUTHCODE")]
    [InlineData("ConnectionStringOverride")]
    [InlineData("untrustedAuthorization")]
    [InlineData("BearerInfo")]
    [InlineData("clientSECRET")]
    [InlineData("tokenPrefix")]
    public void Sensitive_parents_count_once_and_do_not_modify_source_data(string name)
    {
        var original = new JsonObject
        {
            [name] = new JsonObject { ["password"] = "sample" },
            ["items"] = new JsonArray(new JsonObject { ["oTp"] = null }, "plain"),
            ["name"] = "token",
            ["oldValue"] = "old",
            ["newValue"] = "new"
        };
        var saved = original.ToJsonString();

        var result = new JsonMaskingService().ApplyMasking(original);

        Assert.Equal(2, result.MaskedFieldCount);
        var copy = Assert.IsType<JsonObject>(result.Payload);
        Assert.Equal("****", copy[name]?.GetValue<string>());
        Assert.Equal("****", copy["items"]?[0]?["oTp"]?.GetValue<string>());
        Assert.Equal("plain", copy["items"]?[1]?.GetValue<string>());
        Assert.Equal("old", copy["oldValue"]?.GetValue<string>());
        Assert.Equal("new", copy["newValue"]?.GetValue<string>());
        Assert.Equal(saved, original.ToJsonString());
    }

    [Fact]
    public void Serialization_cycles_preserve_the_supplied_object_without_a_partial_copy()
    {
        var cycle = new Dictionary<string, object> { ["Token"] = "sample" };
        cycle["self"] = cycle;

        var result = new JsonMaskingService().ApplyMasking(cycle);

        Assert.Same(cycle, result.Payload);
        Assert.Equal(0, result.MaskedFieldCount);
    }

    [Fact]
    public void Http_options_own_independent_case_insensitive_defaults()
    {
        var isolated = new AuditHttpOptions();
        var other = new AuditHttpOptions();
        Assert.True(other.CaptureBodies);
        Assert.Equal(8192, other.MaxRequestBytes);
        Assert.Equal(16384, other.MaxResponseBytes);
        Assert.Equal(AuditSeverity.Error, other.MinExceptionSeverity);
        Assert.True(other.AllowedContentTypes.SetEquals(["application/json", "APPLICATION/PROBLEM+JSON"]));
        Assert.True(other.ExcludePathStartsWith.SetEquals(["/health", "/metrics", "/openapi", "/scalar", "/swagger", "/_FRAMEWORK"]));

        Assert.True(isolated.ExcludePathStartsWith.Remove("/HEALTH"));
        Assert.True(isolated.AllowedContentTypes.Remove("APPLICATION/JSON"));
        Assert.Contains("/health", other.ExcludePathStartsWith);
        Assert.Contains("application/json", other.AllowedContentTypes);
    }
}
