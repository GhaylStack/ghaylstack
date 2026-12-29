using System.Security.Cryptography;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using Xunit;
using static Files.Tests.Scanning.ScannerFixture;

namespace Files.Tests.Scanning;

public sealed class ClamAvProtocolTests
{
    [Theory]
    [InlineData(Clean, ScanStatus.Clean)]
    [InlineData(Found, ScanStatus.Infected)]
    public async Task Exact_candidate_only_is_framed_and_verified(string reply, ScanStatus expected)
    {
        var data = Enumerable.Range(0, 131077).Select(i => (byte)(i % 251)).ToArray();
        using var rig = new ScannerFixture(data, maxBytes: data.Length) { Length = null };
        var receiver = rig.ServeAsync(reply, fragmentReply: true);
        var scanner = Assert.IsAssignableFrom<IContentBoundFileScanner>(rig.Scanner);
        var result = await scanner.ScanAsync(Key, SHA256.HashData(data), rig.Token);
        var capture = await receiver;
        Assert.True(capture.Complete);
        Assert.Equal([65536, 65536, 5], capture.Frames);
        Assert.Equal(data, capture.Bytes);
        Assert.Equal(expected, result);
        Assert.Equal([Key, Key, Key], rig.Reads);
        Assert.True(rig.Source.Disposed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("stream: OK")]
    [InlineData("stream: OK\n")]
    [InlineData("stream: ok\0")]
    [InlineData("stream: OK \0")]
    [InlineData("stream: OK\0stream: Example FOUND\0")]
    [InlineData("stream: OK\0\0")]
    [InlineData("stream: FOUND\0")]
    [InlineData("stream:  FOUND\0")]
    [InlineData("stream: Example\nOther FOUND\0")]
    [InlineData("stream: ERROR FOUND\0")]
    [InlineData("stream: FOUND FOUND\0")]
    [InlineData("stream: ??? FOUND\0")]
    [InlineData("stream: Heuristics.Limits.Exceeded.MaxFileSize FOUND\0")]
    [InlineData("stream: read failed ERROR\0")]
    [InlineData("INSTREAM size limit exceeded. ERROR\0")]
    [InlineData("other: OK\0")]
    public async Task No_inconclusive_response_authorizes_a_file(string reply)
    {
        using var rig = new ScannerFixture([1, 0, 2]);
        ArgumentNullException.ThrowIfNull(reply);
        var receiver = rig.ServeAsync(reply, fragmentReply: reply.Length is > 11 and < 30);
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.True((await receiver).Complete);
        Assert.True(rig.Source.Disposed);
    }

    [Fact]
    public async Task Oversized_single_reply_fails_even_if_it_looks_like_a_detection()
    {
        using var rig = new ScannerFixture([1]);
        var receiver = rig.ServeAsync("stream: " + new string('X', 1024) + " FOUND\0");
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.True((await receiver).Complete);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Long_or_short_reads_never_send_the_terminal_frame(int declared)
    {
        using var rig = new ScannerFixture([1, 2]);
        rig.Before = rig.Before! with { SizeBytes = declared };
        rig.Length = declared;
        var receiver = rig.ServeAsync(Clean);
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.False((await receiver).Complete);
        Assert.True(rig.Source.Disposed);
    }

    [Theory]
    [InlineData(Clean)]
    [InlineData(Found)]
    public async Task Wrong_digest_rejects_a_verdict_even_when_length_and_metadata_match(string reply)
    {
        using var rig = new ScannerFixture([1, 2]);
        var scanner = Assert.IsAssignableFrom<IContentBoundFileScanner>(rig.Scanner);
        var receiver = rig.ServeAsync(reply);
        var wrong = SHA256.HashData(new byte[] { 2, 1 });
        Assert.Equal(ScanStatus.ScanFailed, await scanner.ScanAsync(Key, wrong, rig.Token));
        Assert.True((await receiver).Complete);
    }

    [Fact]
    public async Task Rejects_a_version_change_after_scan()
    {
        using var rig = new ScannerFixture([1]);
        rig.After = rig.After! with { ETag = "changed" };
        var receiver = rig.ServeAsync(Clean);
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.True((await receiver).Complete);
    }

    [Fact]
    public async Task Disconnect_is_unavailable_and_releases_the_stream()
    {
        using var rig = new ScannerFixture([1]);
        rig.StopListener();
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.True(rig.Source.Disposed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(Clean)]
    public async Task Deadline_fails_closed_if_daemon_holds_the_connection(string reply)
    {
        using var rig = new ScannerFixture([1], timeoutSeconds: 1);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receiver = rig.ServeAsync(reply, afterReply: () => release.Task.WaitAsync(rig.Token));
        var result = await rig.Scanner.ScanAsync(Key, rig.Token);
        release.SetResult();
        Assert.True((await receiver).Complete);
        Assert.Equal(ScanStatus.ScanFailed, result);
    }

    [Fact]
    public async Task Tenant_drift_invalidates_the_verdict_before_another_read()
    {
        using var rig = new ScannerFixture([1]);
        var receiver = rig.ServeAsync(Clean, () =>
        {
            rig.SetTenant("other");
            return Task.CompletedTask;
        });
        Assert.Equal(ScanStatus.ScanFailed, await rig.Scanner.ScanAsync(Key, rig.Token));
        Assert.True((await receiver).Complete);
        Assert.Equal([Key, Key], rig.Reads);
    }

    [Fact]
    public async Task Caller_cancellation_is_distinct_from_an_outage()
    {
        using var rig = new ScannerFixture([1]);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(rig.Token);
        var receiver = rig.ServeAsync("", caller.CancelAsync);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rig.Scanner.ScanAsync(Key, caller.Token).AsTask());
        Assert.Equal(caller.Token, error.CancellationToken);
        Assert.True((await receiver).Complete);
    }

    [Fact]
    public async Task Busy_daemon_does_not_start_another_storage_read()
    {
        using var rig = new ScannerFixture([1], slots: 1);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var receiver = rig.ServeAsync(Clean, () =>
        {
            started.SetResult();
            return release.Task.WaitAsync(rig.Token);
        });
        var first = rig.Scanner.ScanAsync(Key, rig.Token).AsTask();
        await started.Task.WaitAsync(rig.Token);
        var rejected = await rig.Scanner.ScanAsync(Key, rig.Token);
        release.SetResult();
        Assert.Equal(ScanStatus.ScanFailed, rejected);
        Assert.Equal(ScanStatus.Clean, await first);
        Assert.True((await receiver).Complete);
        Assert.Equal(3, rig.Reads.Count);
    }
}
