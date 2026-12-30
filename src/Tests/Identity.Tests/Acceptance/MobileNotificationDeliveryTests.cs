using System.Net;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Identity.Tests.Acceptance;

public sealed class MobileNotificationDeliveryTests : IAsyncLifetime
{
    private const string Home = "acme";
    private const string Away = "globex";
    private const string Purpose = "Mobile.Device.v1";
    private readonly IdentityAcceptanceStore _store = new();
    private readonly EphemeralDataProtectionProvider _protection = new();
    private readonly DeliveryLog _log = new();
    private readonly string _owner = Guid.NewGuid().ToString("D");
    private readonly string _device = $"fixture-{Guid.NewGuid():N}";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync();
        await using var db = _store.Open(Home);
        db.Users.Add(Account(_owner));
        AddSession(db, _owner, Protect(_device));
        await db.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => _store.DisposeAsync();

    [Theory]
    [InlineData(Home, null)]
    [InlineData(Home, "Disabled")]
    [InlineData(Away, "Expo")]
    [InlineData("ACME", "Expo")]
    public async Task WrongProviderOrTenantStopsBeforeOpeningTheClient(string requestedTenant, string? provider)
    {
        using var receiver = new Receiver(_device);
        await NotifyAsync(receiver, requestedTenant: requestedTenant, provider: provider, cancellationToken: Ct);

        Assert.Equal(0, receiver.Clients);
        Assert.Empty(receiver.Attempts);
        Assert.Equal(0, _log.Warnings);
    }

    [Fact]
    public async Task AForeignAccountWithALiveDeviceIsVisibleOnlyInItsOwnTenant()
    {
        var foreign = Guid.NewGuid().ToString("D");
        var otherDevice = Guid.NewGuid().ToString("N");
        await using (var db = _store.Open(Away))
        {
            db.Users.Add(Account(foreign));
            AddSession(db, foreign, Protect(otherDevice));
            await db.SaveChangesAsync(Ct);
        }

        using var receiver = new Receiver(otherDevice);
        await NotifyAsync(receiver, user: foreign, cancellationToken: Ct);
        Assert.Empty(receiver.Attempts);
        await NotifyAsync(receiver, tenant: Away, user: foreign, cancellationToken: Ct);
        Assert.Equal([0], receiver.Attempts);
        Assert.Equal(0, _log.Warnings);
    }

    [Fact]
    public async Task OnlyCurrentBoundSessionsOfTheRecipientGetTheGenericAlertOncePerDistinctDevice()
    {
        var second = _device.ToUpperInvariant();
        await using (var db = _store.Open(Home))
        {
            var peer = Guid.NewGuid().ToString("D");
            db.Users.Add(Account(peer));
            AddSession(db, peer, Protect("peer"));
            AddSession(db, _owner, null);
            AddSession(db, _owner, Protect("expired"), expired: true);
            AddSession(db, _owner, Protect("revoked"), revoked: true);
            // Independent protection of the same destination must still collapse to one send.
            AddSession(db, _owner, Protect(_device));
            AddSession(db, _owner, Protect(second));
            await db.SaveChangesAsync(Ct);
        }

        using var receiver = new Receiver(_device, second);
        await NotifyAsync(receiver, provider: "eXpO", cancellationToken: Ct);
        Assert.Equal([0, 1], receiver.Attempts.Order());
        Assert.Equal(0, _log.Warnings);

        // A new notification has its own set of destinations.
        await NotifyAsync(receiver, cancellationToken: Ct);
        Assert.Equal([0, 0, 1, 1], receiver.Attempts.Order());
        Assert.Equal(0, _log.Warnings);
    }

    [Fact]
    public async Task AnUnavailableProtectionKeySkipsOnlyThatDeviceAndLogsOneGenericWarning()
    {
        var separate = new EphemeralDataProtectionProvider().CreateProtector(Purpose);
        await using (var db = _store.Open(Home))
        {
            AddSession(db, _owner, separate.Protect(Guid.NewGuid().ToString("N")));
            await db.SaveChangesAsync(Ct);
        }

        using var receiver = new Receiver(_device);
        await NotifyAsync(receiver, cancellationToken: Ct);

        Assert.Equal([0], receiver.Attempts);
        Assert.Equal(1, _log.Warnings);
    }

    [Fact]
    public Task UnsuccessfulHttpStatusWarnsAndContinues() =>
        VerifyFailureAsync(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));

    [Fact]
    public Task TransportExceptionWarnsAndContinues() =>
        VerifyFailureAsync(_ => Task.FromException<HttpResponseMessage>(new HttpRequestException("Synthetic failure.")));

    [Fact]
    public Task TransportCancellationWithoutCallerCancellationWarnsAndContinues() =>
        VerifyFailureAsync(_ => Task.FromCanceled<HttpResponseMessage>(new CancellationToken(canceled: true)));

    private async Task VerifyFailureAsync(Func<CancellationToken, Task<HttpResponseMessage>> failure)
    {
        var second = Guid.NewGuid().ToString("N");
        await using (var db = _store.Open(Home))
        {
            // Either device can be first. Neither should be retried from a duplicate row.
            AddSession(db, _owner, Protect(_device));
            AddSession(db, _owner, Protect(second));
            AddSession(db, _owner, Protect(second));
            await db.SaveChangesAsync(Ct);
        }

        using var receiver = new Receiver(_device, second) { FirstResponse = failure };
        await NotifyAsync(receiver, cancellationToken: Ct);

        Assert.Equal([0, 1], receiver.Attempts.Order());
        Assert.Equal(1, _log.Warnings);
    }

    [Fact]
    public async Task PreCanceledSelectionNeverOpensTheClient()
    {
        using var receiver = new Receiver(_device);
        var canceled = new CancellationToken(canceled: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NotifyAsync(receiver, cancellationToken: canceled));
        Assert.Equal(0, receiver.Clients);
        Assert.Equal(0, _log.Warnings);
    }

    [Fact]
    public async Task CallerCancellationReachesTheTransportAndStopsTheRemainingSendsWithoutWarning()
    {
        var second = Guid.NewGuid().ToString("N");
        await using (var db = _store.Open(Home))
        {
            AddSession(db, _owner, Protect(second));
            await db.SaveChangesAsync(Ct);
        }

        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var receiver = new Receiver(_device, second)
        {
            FirstResponse = async token =>
            {
                await caller.CancelAsync();
                Assert.True(token.IsCancellationRequested);
                return await Task.FromCanceled<HttpResponseMessage>(token);
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NotifyAsync(receiver, cancellationToken: caller.Token));
        Assert.Single(receiver.Attempts);
        Assert.Equal(0, _log.Warnings);
    }

    private async Task NotifyAsync(Receiver receiver, string tenant = Home, string? requestedTenant = null,
        string? user = null, string? provider = "Expo", CancellationToken cancellationToken = default)
    {
        var selection = new StaticMultiTenantContextAccessor<AppTenantInfo>(new(tenant, tenant));
        await using var db = _store.Open(selection);
        using var config = new ConfigurationManager { ["MobilePush:Provider"] = provider };
        var delivery = new MobileNotificationDelivery(db, _protection, config, selection, receiver, _log);
        await delivery.NotifyAsync(requestedTenant ?? tenant, user ?? _owner, cancellationToken);
    }

    private string Protect(string destination) => _protection.CreateProtector(Purpose).Protect(destination);

    private static GhaylUser Account(string id) => new() { Id = id, UserName = id, IsActive = true };

    private static void AddSession(IdentityDbContext db, string user, string? binding, bool expired = false, bool revoked = false)
    {
        var session = UserSession.Create(user, Guid.NewGuid().ToString("N"), "192.0.2.1", "fixture",
            DateTime.UtcNow.AddDays(expired ? -1 : 1));
        if (revoked) session.Revoke(tenantId: Home);
        // Keep a stale binding on the revoked fixture to exercise the revocation filter independently.
        db.UserSessions.Add(session).Property(row => row.ProtectedDeviceToken).CurrentValue = binding;
    }

    // Terminal handler. Keep only destination indexes, including in failed assertions.
    private sealed class Receiver(params string[] destinations) : HttpMessageHandler, IHttpClientFactory
    {
        internal int Clients { get; private set; }
        internal List<int> Attempts { get; } = [];
        internal Func<CancellationToken, Task<HttpResponseMessage>>? FirstResponse { get; init; }

        public HttpClient CreateClient(string name)
        {
            Assert.Equal("MobilePush", name);
            Clients++;
            return new HttpClient(this, disposeHandler: false);
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            bool correctEndpoint = request.RequestUri?.AbsoluteUri == "https://exp.host/--/api/v2/push/send";
            Assert.True(correctEndpoint);
            Assert.NotNull(request.Content);
            Assert.Equal("application/json", request.Content.Headers.ContentType?.MediaType);
            using var payload = JsonDocument.Parse(await request.Content.ReadAsByteArrayAsync(cancellationToken));
            var root = payload.RootElement;
            bool generic = root.EnumerateObject().Count() == 3 &&
                root.GetProperty("body").ValueEquals("New notification") && root.GetProperty("sound").ValueEquals("default");
            Assert.True(generic);
            var to = root.GetProperty("to");
            int index = Array.FindIndex(destinations, item => to.ValueEquals(item));
            Assert.InRange(index, 0, destinations.Length - 1);
            Attempts.Add(index);
            if (Attempts.Count == 1 && FirstResponse is not null) return await FirstResponse(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    private sealed class DeliveryLog : ILogger<MobileNotificationDelivery>
    {
        private const string Message = "Mobile notification delivery unavailable";
        internal int Warnings { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            bool safe = logLevel == LogLevel.Warning && eventId is { Id: 241, Name: "MobilePushUnavailable" } &&
                exception is null && formatter(state, exception) == Message &&
                state is IReadOnlyList<KeyValuePair<string, object?>> { Count: 1 } fields &&
                fields[0] is { Key: "{OriginalFormat}", Value: Message };
            Assert.True(safe);
            Warnings++;
        }
    }
}
