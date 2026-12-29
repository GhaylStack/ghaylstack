using GhaylStack.Framework.Web.Realtime;
using Xunit;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class PresenceTransitionTests
{
    [Fact]
    public void SnapshotUsesExactDistinctIdentitiesAndBelongsToOneHost()
    {
        PresenceTracker local = new();
        PresenceTracker peer = new();
        Assert.True(local.Connect("visitor"));
        Assert.False(local.Connect("visitor"));
        Assert.False(local.Disconnect("visitor"));
        Assert.False(peer.IsOnline("visitor"));

        IReadOnlyDictionary<string, bool> snapshot = local.GetStatus(
            ["VISITOR", "visitor", "visitor", null!, " ", "", "absent"]);
        Assert.True(local.Disconnect("visitor"));
        Assert.False(local.Disconnect("visitor"));
        Assert.False(local.IsOnline("visitor"));
        Assert.Equal(3, snapshot.Count);
        Assert.True(snapshot["visitor"]);
        Assert.False(snapshot["VISITOR"]);
        Assert.False(snapshot["absent"]);
    }

    [Fact]
    public void BlankMutationsAreRejectedAndBlankReadsAreOffline()
    {
        PresenceTracker tracker = new();
        Assert.Throws<ArgumentNullException>(() => tracker.GetStatus(null!));
        foreach (string id in new[] { null!, string.Empty, " \t\n" })
        {
            Assert.ThrowsAny<ArgumentException>(() => tracker.Connect(id));
            Assert.ThrowsAny<ArgumentException>(() => tracker.Disconnect(id));
            Assert.False(tracker.IsOnline(id));
        }
    }

    [Fact]
    public async Task MultipleTabsHaveOneFirstArrivalAndOneLastDeparture()
    {
        PresenceTracker tracker = new();
        bool[] arrivals = await SimultaneousAsync(200, () => tracker.Connect("reader"));
        Assert.Single(arrivals, changed => changed);
        Assert.True(tracker.IsOnline("reader"));
        bool[] departures = await SimultaneousAsync(200, () => tracker.Disconnect("reader"));
        Assert.Single(departures, changed => changed);
        Assert.False(tracker.IsOnline("reader"));
        Assert.False(tracker.Disconnect("reader"));
    }

    [Fact]
    public async Task AReplacementRacingTheLastTabNeverDisappears()
    {
        PresenceTracker tracker = new();
        for (int iteration = 0; iteration < 500; iteration++)
        {
            Assert.True(tracker.Connect("reader"));
            TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<bool> arrive = AfterAsync(start.Task, () => tracker.Connect("reader"));
            Task<bool> leave = AfterAsync(start.Task, () => tracker.Disconnect("reader"));
            start.SetResult();
            Assert.Equal(await arrive.ConfigureAwait(true), await leave.ConfigureAwait(true));
            Assert.True(tracker.IsOnline("reader"));
            Assert.True(tracker.Disconnect("reader"));
        }
    }

    private static Task<bool[]> SimultaneousAsync(int count, Func<bool> mutation)
    {
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool>[] calls = Enumerable.Range(0, count).Select(_ => AfterAsync(start.Task, mutation)).ToArray();
        start.SetResult();
        return Task.WhenAll(calls);
    }

    private static async Task<bool> AfterAsync(Task signal, Func<bool> mutation)
    {
        await signal.ConfigureAwait(false);
        return mutation();
    }
}
