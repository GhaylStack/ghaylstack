using GhaylStack.CLI.Commands;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += RequestStop;
try
{
    CheckArguments(args);
    var app = new CommandApp();
    app.Configure(config =>
    {
        config.SetApplicationName("g");
        config.SetApplicationVersion(CliVersion.Current);
        config.UseStrictParsing();
        config.PropagateExceptions();

        config.AddCommand<NewCommand>("new")
            .WithDescription("Generate a detached GhaylStack application.")
            .WithExample("new", "Acme.Shop", "--dry-run");
        config.AddCommand<RunCommand>("run")
            .WithDescription("Start a generated project or preview its launch command.");
        config.AddCommand<DoctorCommand>("doctor")
            .WithDescription("Check this computer's development prerequisites.");
        config.AddCommand<InfoCommand>("info")
            .WithDescription("Show local versions and the latest NuGet releases.");
        config.AddCommand<UpdateCommand>("update")
            .WithDescription("Update the global CLI and install the latest starter.");
    });

    int exit = await app.RunAsync(args, stop.Token).ConfigureAwait(false);
    return stop.IsCancellationRequested ? 130 : exit;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    return 130;
}
catch (Exception error)
{
    return Terminal.Error(error.Message);
}
finally
{
    Console.CancelKeyPress -= RequestStop;
}

void RequestStop(object? sender, ConsoleCancelEventArgs e)
{
    e.Cancel = true;
    stop.Cancel();
}

// Spectre accepts a pass-through tail and optional boolean values on flags.
// This tool never forwards user switches and a dry run must never become a write.
static void CheckArguments(string[] arguments)
{
    for (int i = 0; i < arguments.Length; i++)
    {
        string token = arguments[i];
        if (!token.StartsWith('-', StringComparison.Ordinal))
        {
            continue;
        }

        int split = token.IndexOfAny(['=', ':']);
        string key = split < 0 ? token : token[..split];
        string? next = i + 1 < arguments.Length ? arguments[i + 1] : null;
        string? value = split < 0 ? next : token[(split + 1)..];
        switch (key.ToUpperInvariant())
        {
            case "--":
                throw new ArgumentException("Pass-through arguments are not supported.");
            case "--OUTPUT":
            case "-O":
                if (string.IsNullOrWhiteSpace(value) || (split < 0 && value.StartsWith('-', StringComparison.Ordinal)))
                {
                    throw new ArgumentException("Provide a directory after --output.");
                }

                break;
            case "--GIT":
                if (!bool.TryParse(value, out _))
                {
                    throw new ArgumentException("Use --git true or --git false.");
                }

                break;
            default:
                if (split >= 0 || bool.TryParse(next, out _))
                {
                    throw new ArgumentException($"Option '{key}' does not take a value.");
                }

                break;
        }
    }
}
