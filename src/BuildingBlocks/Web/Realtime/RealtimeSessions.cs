using Microsoft.AspNetCore.SignalR;

namespace GhaylStack.Framework.Web.Realtime;

/// <summary>
/// A host's live connections. Admission, withdrawal and revocation are ordered per tenant and subject.
/// Never hold a synchronous lock over a handler, I/O or a caller's continuation.
/// </summary>
internal sealed class RealtimeSessions
{
    private readonly Lock _gate = new();
    private bool _accepting = true;
    private readonly Dictionary<string, Task> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<HubCallerContext>> _connections = new(StringComparer.Ordinal);

    internal async Task InOrderAsync(string key, Func<Task> operation)
    {
        TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous;
        lock (_gate)
        {
            previous = _last.GetValueOrDefault(key, Task.CompletedTask);
            _last[key] = done.Task;
        }

        try
        {
            await previous.ConfigureAwait(false);
            await operation().ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_last[key], done.Task))
                {
                    _last.Remove(key);
                }
            }

            done.SetResult();
        }
    }

    internal bool TryAdd(string key, HubCallerContext context)
    {
        lock (_gate)
        {
            if (!_accepting)
            {
                return false;
            }

            if (!_connections.TryGetValue(key, out HashSet<HubCallerContext>? members))
            {
                members = [];
                _connections.Add(key, members);
            }

            return members.Add(context);
        }
    }

    internal void Remove(string key, HubCallerContext context)
    {
        lock (_gate)
        {
            if (_connections.TryGetValue(key, out HashSet<HubCallerContext>? members) &&
                members.Remove(context) && members.Count == 0)
            {
                _connections.Remove(key);
            }
        }
    }

    internal void ResumeAdmissions()
    {
        lock (_gate)
        {
            _accepting = true;
        }
    }

    internal void AbortAll(bool suspendAdmissions = false)
    {
        HubCallerContext[] sockets;
        lock (_gate)
        {
            if (suspendAdmissions)
            {
                _accepting = false;
            }

            sockets = [.. _connections.Values.SelectMany(group => group)];
        }

        foreach (HubCallerContext socket in sockets)
        {
            socket.Abort();
        }
    }

    internal HubCallerContext[] Snapshot(string key)
    {
        lock (_gate)
        {
            return _connections.TryGetValue(key, out HashSet<HubCallerContext>? members) ? [.. members] : [];
        }
    }
}
