using GhaylStack.CLI.Commands;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

var app = new CommandApp();

app.Configure(config =>
{
    config.SetApplicationName("g");
    config.SetApplicationVersion(CliVersion.Current);

    // Reject unknown options. Lenient parsing silently drops a typo or the `dotnet new ghaylstack`
    // spelling (`--aspire false`) and scaffolds a different project than the one asked for.
    config.UseStrictParsing();

    config.AddCommand<NewCommand>("new")
        .WithDescription("Create a new GhaylStack .NET project.")
        .WithExample("new", "MyApp")
        .WithExample("new", "MyApp", "--no-aspire", "--no-frontend");

    config.AddCommand<RunCommand>("run")
        .WithDescription("Start a generated project by name or full path without changing directories.")
        .WithExample("run", "FMS")
        .WithExample("run", "FMS", "--dry-run");

    config.AddCommand<DoctorCommand>("doctor")
        .WithDescription("Check your development environment for required tools.");

    config.AddCommand<InfoCommand>("info")
        .WithDescription("Show CLI and template version information.");

    config.AddCommand<UpdateCommand>("update")
        .WithDescription("Update the GhaylStack CLI tool and dotnet new template to the latest version.");
});

return await app.RunAsync(args).ConfigureAwait(false);
