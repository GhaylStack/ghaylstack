using System.Globalization;
using global::Serilog;
using global::Serilog.Core;

namespace GhaylStack.Framework.Web.Observability.Logging.Serilog;

public static class StaticLogger
{
    private static readonly Lock Initialization = new();

    public static void EnsureInitialized()
    {
        lock (Initialization)
        {
            if (Log.Logger is Logger)
            {
                return;
            }

            Log.Logger = new LoggerConfiguration()
                .Enrich.FromLogContext()
                .WriteTo.Console(
                    outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}",
                    formatProvider: CultureInfo.InvariantCulture)
                .CreateLogger();
        }
    }
}
