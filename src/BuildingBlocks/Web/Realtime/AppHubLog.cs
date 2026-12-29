using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Web.Realtime;

internal static partial class AppHubLog
{
    // The original public logging signature is retained. Identifiers stay out of telemetry.
    public static void Connected(ILogger logger, string connectionId, string userId, int channelCount)
    {
        ArgumentNullException.ThrowIfNull(logger);
        WriteConnected(logger, channelCount);
    }

    [LoggerMessage(1, LogLevel.Debug, "Realtime connection subscribed to {ChannelCount} chat channels.")]
    private static partial void WriteConnected(ILogger logger, int channelCount);

    [LoggerMessage(2, LogLevel.Warning, "Realtime presence update exceeded the disconnect delivery window.")]
    internal static partial void DisconnectTimedOut(ILogger logger);

    [LoggerMessage(3, LogLevel.Error, "Realtime membership removal could not be delivered. Local sessions were closed.")]
    internal static partial void RemovalFailed(ILogger logger);
}
