using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Persistence;

public sealed partial class DatabaseOptionsStartupLogger(
    ILogger<DatabaseOptionsStartupLogger> logger,
    IOptions<DatabaseOptions> options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        LogProvider(logger, options.Value.Provider);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Database provider {Provider}")]
    private static partial void LogProvider(ILogger logger, string provider);
}
