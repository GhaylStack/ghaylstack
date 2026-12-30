using System.Diagnostics.Metrics;

namespace GhaylStack.Modules.Identity;

public sealed class IdentityMetrics : IDisposable
{
    public const string MeterName = "GhaylStack.Modules.Identity";

    private readonly Counter<long> _tokens;
    private readonly Meter _meter;
    private int _disposed;

    public IdentityMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        _meter = meterFactory.Create(MeterName);
        _tokens = _meter.CreateCounter<long>("identity_tokens_generated", unit: "tokens");
    }

    public void TokenGenerated(string emailId)
    {
        // Keep named callers compatible without passing any personal dimension to listeners.
        _ = emailId;
        if (Volatile.Read(ref _disposed) == 0)
        {
            _tokens.Add(1);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _meter.Dispose();
        }
    }
}
