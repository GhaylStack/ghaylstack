namespace GhaylStack.Framework.Eventing;

public static class EventingConstants
{
    public const string SchemaName = "framework";
}

public sealed class EventingOptions
{
    private const int BatchSize = 100;
    private const int RetryLimit = 5;
    private const int FirstDelay = 30;
    private const int MaxDelay = 3600;
    private const int Lease = 300;
    private const int Interval = 10;

    public string Provider { get; set; } = "InMemory";
    public int OutboxBatchSize { get; set; } = BatchSize;
    public int OutboxMaxRetries { get; set; } = RetryLimit;
    public int OutboxRetryBaseDelaySeconds { get; set; } = FirstDelay;
    public int OutboxRetryMaxDelaySeconds { get; set; } = MaxDelay;
    public int OutboxClaimLeaseSeconds { get; set; } = Lease;
    public int OutboxDispatchIntervalSeconds { get; set; } = Interval;
    public bool EnableInbox { get; set; } = true;
    public bool UseHostedServiceDispatcher { get; set; } = true;

    internal int Batch => OutboxBatchSize > 0 ? OutboxBatchSize : BatchSize;
    internal int Attempts => OutboxMaxRetries > 0 ? OutboxMaxRetries : RetryLimit;
    internal TimeSpan ClaimDuration => TimeSpan.FromSeconds(OutboxClaimLeaseSeconds > 0 ? OutboxClaimLeaseSeconds : Lease);
    internal TimeSpan PollDelay => TimeSpan.FromSeconds(OutboxDispatchIntervalSeconds > 0 ? OutboxDispatchIntervalSeconds : Interval);

    internal TimeSpan RetryDelay(int previousFailures)
    {
        int start = OutboxRetryBaseDelaySeconds > 0 ? OutboxRetryBaseDelaySeconds : FirstDelay;
        int cap = OutboxRetryMaxDelaySeconds > 0 ? OutboxRetryMaxDelaySeconds : MaxDelay;
        // After 31 doublings every positive int has reached any possible configured cap.
        long seconds = (long)start << Math.Clamp(previousFailures, 0, 31);
        return TimeSpan.FromSeconds(Math.Min(seconds, cap));
    }
}
