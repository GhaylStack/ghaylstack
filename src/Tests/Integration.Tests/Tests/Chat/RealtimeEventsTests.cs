using System.Net.Http.Json;
using System.IdentityModel.Tokens.Jwt;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.Extensions.DependencyInjection;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;
using Microsoft.AspNetCore.SignalR.Client;

namespace Integration.Tests.Tests.Chat;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class RealtimeEventsTests
{
    private const string ChatBasePath = "/api/v1/chat";
    private const string HubPath = "/api/v1/realtime/hub";
    private static readonly TimeSpan EventTimeout = TimeSpan.FromSeconds(5);

    private readonly GhaylWebApplicationFactory _factory;
    private readonly AuthHelper _auth;

    public RealtimeEventsTests(GhaylWebApplicationFactory factory)
    {
        _factory = factory;
        _auth = new AuthHelper(factory);
    }

    [Fact]
    public async Task SendingMessage_Should_Fire_ChatMessageCreated_To_Channel_Members()
    {
        var token = await _auth.GetRootAdminTokenAsync();
        await using var server = new RealtimeTestHost(_factory);
        using var client = server.CreateClient(token.AccessToken);
        var channelId = await CreateChannelAsync(client, UniqueName("Realtime"));

        await using var socket = await server.ConnectAsync(token.AccessToken);
        var hub = socket.Connection;
        using var inbox = new EventInbox<MessageDto>(hub, "ChatMessageCreated");

        await SendMessageAsync(client, channelId, "live!");

        var received = await inbox.WaitForFirstAsync(m => m.ChannelId == channelId, EventTimeout);
        received.ShouldNotBeNull("Expected ChatMessageCreated for the new channel");
        received.Body.ShouldBe("live!");
    }

    [Fact]
    public async Task EditingMessage_Should_Fire_ChatMessageEdited()
    {
        var token = await _auth.GetRootAdminTokenAsync();
        await using var server = new RealtimeTestHost(_factory);
        using var client = server.CreateClient(token.AccessToken);
        var channelId = await CreateChannelAsync(client, UniqueName("Edit"));
        var messageId = await SendMessageAsync(client, channelId, "before");

        await using var socket = await server.ConnectAsync(token.AccessToken);
        var hub = socket.Connection;
        using var inbox = new EventInbox<MessageDto>(hub, "ChatMessageEdited");

        using var edit = await client.PutAsJsonAsync($"{ChatBasePath}/messages/{messageId}", new { body = "after" });
        edit.StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);

        var received = await inbox.WaitForFirstAsync(m => m.Id == messageId, EventTimeout);
        received.ShouldNotBeNull();
        received.Body.ShouldBe("after");
    }

    [Fact]
    public async Task DeletingMessage_Should_Fire_ChatMessageDeleted()
    {
        var token = await _auth.GetRootAdminTokenAsync();
        await using var server = new RealtimeTestHost(_factory);
        using var client = server.CreateClient(token.AccessToken);
        var channelId = await CreateChannelAsync(client, UniqueName("Del"));
        var messageId = await SendMessageAsync(client, channelId, "delete me");

        await using var socket = await server.ConnectAsync(token.AccessToken);
        var hub = socket.Connection;
        using var inbox = new EventInbox<DeletedPayload>(hub, "ChatMessageDeleted");

        using var del = await client.DeleteAsync($"{ChatBasePath}/messages/{messageId}");
        del.StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);

        var received = await inbox.WaitForFirstAsync(p => p.MessageId == messageId, EventTimeout);
        received.ShouldNotBeNull();
        received.ChannelId.ShouldBe(channelId);
    }

    [Fact]
    public async Task MarkChannelRead_Should_Fire_ChatChannelRead_To_Self()
    {
        var token = await _auth.GetRootAdminTokenAsync();
        await using var server = new RealtimeTestHost(_factory);
        using var client = server.CreateClient(token.AccessToken);
        var channelId = await CreateChannelAsync(client, UniqueName("Read"));
        var messageId = await SendMessageAsync(client, channelId, "ping");

        await using var socket = await server.ConnectAsync(token.AccessToken);
        var hub = socket.Connection;
        using var inbox = new EventInbox<ReadPayload>(hub, "ChatChannelRead");

        using var mark = await client.PostAsJsonAsync($"{ChatBasePath}/channels/{channelId}/read", new { messageId });
        mark.StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);

        var received = await inbox.WaitForFirstAsync(p => p.ChannelId == channelId, EventTimeout);
        received.ShouldNotBeNull();
        received.LastReadMessageId.ShouldBe(messageId);
    }

    [Fact]
    public async Task Hub_Should_Reject_Unauthenticated_Connections()
    {
        await using var server = new RealtimeTestHost(_factory);
        using var client = server.CreateClient(null);
        using var response = await client.PostAsync(HubPath + "/negotiate?negotiateVersion=1", null);
        response.StatusCode.ShouldBe(System.Net.HttpStatusCode.Unauthorized);

        await using var socket = server.CreateSocket(null);
        await Should.ThrowAsync<System.Net.WebSockets.WebSocketException>(() => socket.StartAsync());
    }

    [Fact]
    public async Task Open_socket_rejects_the_next_invocation_after_revocation()
    {
        var token = await _auth.GetRootAdminTokenAsync();
        var binding = new JwtSecurityTokenHandler().ReadJwtToken(token.AccessToken).Claims
            .Single(c => c.Type == ClaimConstants.SessionId).Value;
        using var client = await _auth.CreateRootAdminClientAsync();
        var channel = await CreateChannelAsync(client, UniqueName("BoundSocket"));
        await using var server = new RealtimeTestHost(_factory);
        await using var socket = server.CreateSocket(token.AccessToken);
        var hub = socket.Connection;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ =>
        {
            closed.TrySetResult();
            return Task.CompletedTask;
        };
        await socket.StartAsync();
        await hub.InvokeAsync("JoinChannel", channel).WaitAsync(TimeSpan.FromSeconds(15));
        var revoke = await client.DeleteAsync($"{TestConstants.IdentityBasePath}/sessions/{binding}");
        revoke.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var failure = await Record.ExceptionAsync(() => hub.InvokeAsync("JoinChannel", channel).WaitAsync(TimeSpan.FromSeconds(15)));
        failure.ShouldNotBeNull();
        failure.ShouldNotBeOfType<TimeoutException>();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    [Fact]
    public async Task Idle_socket_closes_when_its_authentication_ticket_expires()
    {
        await using var server = new RealtimeTestHost(_factory);
        var login = await _auth.GetRootAdminTokenAsync();
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken);
        var claims = jwt.Claims.Where(c => c.Type is not ("exp" or "iss" or "aud"));
        await using var scope = _factory.Services.CreateAsyncScope();
        var issued = await scope.ServiceProvider.GetRequiredService<ITokenService>()
            .IssueAccessOnlyAsync(jwt.Subject, claims, TimeSpan.FromSeconds(15));
        await using var socket = server.CreateSocket(issued.AccessToken);
        var hub = socket.Connection;
        var closed = new TaskCompletionSource<DateTime>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ =>
        {
            closed.TrySetResult(DateTime.UtcNow);
            return Task.CompletedTask;
        };
        await socket.StartAsync();
        hub.State.ShouldBe(HubConnectionState.Connected);
        var expiry = new JwtSecurityTokenHandler().ReadJwtToken(issued.AccessToken).ValidTo;
        DateTime.UtcNow.ShouldBeLessThan(expiry);

        // No client method or explicit disconnect triggers the close.
        var disconnected = await closed.Task.WaitAsync(TimeSpan.FromSeconds(45));
        disconnected.ShouldBeGreaterThanOrEqualTo(expiry);
    }

    private static string UniqueName(string prefix) =>
        $"chat-rt-{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static async Task<Guid> CreateChannelAsync(HttpClient client, string name)
    {
        using var response = await client.PostAsJsonAsync($"{ChatBasePath}/channels", new
        {
            name,
            description = (string?)null,
            isPrivate = false,
        });
        return await response.DeserializeAsync<Guid>();
    }

    private static async Task<Guid> SendMessageAsync(HttpClient client, Guid channelId, string body)
    {
        using var response = await client.PostAsJsonAsync(
            $"{ChatBasePath}/channels/{channelId}/messages",
            new { body, parentMessageId = (Guid?)null, attachments = Array.Empty<object>() });
        var message = await response.DeserializeAsync<MessageDto>();
        return message.Id;
    }

    private sealed class EventInbox<T> : IDisposable
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<T> _items = new();
        private readonly System.Threading.SemaphoreSlim _signal = new(0);
        private readonly IDisposable _subscription;

        public EventInbox(HubConnection connection, string eventName)
        {
            _subscription = connection.On<T>(eventName, payload =>
            {
                _items.Enqueue(payload);
                _signal.Release();
            });
        }

        public async Task<T?> WaitForFirstAsync(Func<T, bool> predicate, TimeSpan timeout)
        {
            using var cts = new CancellationTokenSource(timeout);
            // Drain anything that arrived before we started awaiting.
            if (TryFindMatch(predicate, out var prearrived))
            {
                return prearrived;
            }
            try
            {
                while (await _signal.WaitAsync(timeout, cts.Token).ConfigureAwait(false))
                {
                    if (TryFindMatch(predicate, out var hit)) return hit;
                }
            }
            catch (OperationCanceledException)
            {
                // Fall through to return null on timeout.
            }
            return default;
        }

        private bool TryFindMatch(Func<T, bool> predicate, out T match)
        {
            // Drain all queued items into a snapshot list, find the first match, requeue the rest.
            var snapshot = new List<T>();
            while (_items.TryDequeue(out var item)) snapshot.Add(item);

            int matchIndex = snapshot.FindIndex(p => predicate(p));
            if (matchIndex < 0)
            {
                foreach (var item in snapshot) _items.Enqueue(item);
                match = default!;
                return false;
            }
            match = snapshot[matchIndex];
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (i != matchIndex) _items.Enqueue(snapshot[i]);
            }
            return true;
        }

        public void Dispose()
        {
            _subscription.Dispose();
            _signal.Dispose();
        }
    }

    private sealed record DeletedPayload(Guid ChannelId, Guid MessageId);
    private sealed record ReadPayload(Guid ChannelId, Guid LastReadMessageId);
}
