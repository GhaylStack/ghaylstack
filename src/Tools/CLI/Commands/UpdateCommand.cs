using GhaylStack.CLI.Infrastructure;
using Spectre.Console;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class UpdateCommand : AsyncCommand
{
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        AnsiConsole.MarkupLine($"[bold {GhaylConstants.AccentColor}]Updating GhaylStack tools...[/]");
        AnsiConsole.WriteLine();

        bool cliSuccess = await RunUpdateStepAsync(
            "Updating GhaylStack CLI",
            "dotnet", $"tool update -g {GhaylConstants.CliPackageId}",
            cancellationToken).ConfigureAwait(false);

        bool templateSuccess = await RunUpdateStepAsync(
            "Updating GhaylStack template",
            "dotnet", $"new install {GhaylConstants.TemplatePackageId}",
            cancellationToken).ConfigureAwait(false);

        AnsiConsole.WriteLine();

        bool allSuccess = cliSuccess && templateSuccess;
        if (allSuccess)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.SuccessColor}]All updates complete.[/]");
        }
        else
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.WarningColor}]Some updates failed. Check the output above.[/]");
        }

        return allSuccess ? 0 : 1;
    }

    private static async Task<bool> RunUpdateStepAsync(
        string description, string command, string arguments, CancellationToken cancellationToken)
    {
        return await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse(GhaylConstants.AccentColor))
            .StartAsync(description, async _ =>
            {
                int exitCode = await ProcessRunner.RunAsync(
                    command, arguments,
                    showOutput: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (exitCode == 0)
                {
                    AnsiConsole.MarkupLine($"  [{GhaylConstants.SuccessColor}]{description}: done[/]");
                    return true;
                }

                AnsiConsole.MarkupLine($"  [{GhaylConstants.ErrorColor}]{description}: failed (exit code {exitCode})[/]");
                return false;
            }).ConfigureAwait(false);
    }
}
