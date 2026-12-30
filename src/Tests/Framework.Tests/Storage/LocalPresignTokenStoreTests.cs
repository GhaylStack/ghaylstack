using GhaylStack.Framework.Storage.Local;
using Shouldly;
using Xunit;

namespace Framework.Tests.Storage;

public sealed class LocalPresignTokenStoreTests
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private readonly LocalPresignTokenStore _store = new();

    [Fact]
    public void IssueThenConsume_Should_ReturnToken_When_NotExpired()
    {
        const string key = "uploads/probe/file.png";
        const string mediaType = "image/png";
        const int byteLimit = 2048;

        var issued = _store.Issue(key, mediaType, byteLimit, Lifetime);
        issued.ShouldNotBeNullOrWhiteSpace();

        var upload = _store.Consume(issued).ShouldNotBeNull();
        upload.StorageKey.ShouldBe(key);
        upload.ContentType.ShouldBe(mediaType);
        upload.MaxBytes.ShouldBe(byteLimit);
    }

    [Fact]
    public void Consume_Should_ReturnNull_When_TokenAlreadyConsumed()
    {
        var singleUse = _store.Issue("k", "text/plain", 1, Lifetime);

        _store.Consume(singleUse).ShouldNotBeNull();
        _store.Consume(singleUse).ShouldBeNull();
    }

    [Fact]
    public void Consume_Should_ReturnNull_When_TokenUnknown()
    {
        _store.Consume("does-not-exist").ShouldBeNull();
    }

    [Fact]
    public void Consume_Should_ReturnNull_When_TokenExpired()
    {
        var expired = _store.Issue("k", "text/plain", 1, -Lifetime);
        _store.Consume(expired).ShouldBeNull();
    }
}
