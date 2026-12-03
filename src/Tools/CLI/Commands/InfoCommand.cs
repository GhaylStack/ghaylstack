using GhaylStack.CLI.Infrastructure;
using Spectre.Console;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class InfoCommand : AsyncCommand
{
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        string currentVersion = CliVersion.Current;

        AnsiConsole.MarkupLine($"[bold {GhaylConstants.AccentColor}]GhaylStack .NET Starter Kit CLI[/]");
        AnsiConsole.WriteLine();

        var table = new Table()
            .Border(TableBorder.Rounded)
            .HideHeaders()
            .AddColumn("Key")
            .AddColumn("Value");

        table.AddRow("CLI Version", $"[bold]{currentVersion.EscapeMarkup()}[/]");

        // Run NuGet + template checks in parallel
        Task<string?> latestCliTask = NuGetClient.GetLatestVersionAsync(GhaylConstants.CliPackageId, cancellationToken);
        Task<string?> templateVersionTask = NuGetClient.GetInstalledTemplateVersionAsync(cancellationToken);
        Task<string?> latestTemplateTask = NuGetClient.GetLatestVersionAsync(GhaylConstants.TemplatePackageId, cancellationToken);
        Task<(bool, string)> sdkTask = ProcessRunner.CaptureAsync("dotnet", "--version", cancellationToken);

        await Task.WhenAll(latestCliTask, templateVersionTask, latestTemplateTask, sdkTask).ConfigureAwait(false);

        string? latestCli = await latestCliTask.ConfigureAwait(false);
        string? templateVersion = await templateVersionTask.ConfigureAwait(false);
        string? latestTemplate = await latestTemplateTask.ConfigureAwait(false);
        (bool sdkOk, string sdkVersion) = await sdkTask.ConfigureAwait(false);

        // Latest CLI
        if (latestCli is not null)
        {
            bool updateAvailable = VersionComparer.IsNewer(latestCli, currentVersion);
            table.AddRow("Latest CLI", updateAvailable
                ? $"[{GhaylConstants.WarningColor}]{latestCli} (update available — run 'g update')[/]"
                : $"[{GhaylConstants.SuccessColor}]{latestCli} (up to date)[/]");
        }
        else
        {
            table.AddRow("Latest CLI", $"[{GhaylConstants.DimColor}]could not check[/]");
        }

        // Template version
        string templateDisplay;
        if (templateVersion is null)
            templateDisplay = $"[{GhaylConstants.DimColor}]not installed[/]";
        else
            templateDisplay = char.IsDigit(templateVersion[0]) ? $"v{templateVersion}" : templateVersion;
        table.AddRow("Template", templateDisplay);

        if (latestTemplate is not null)
        {
            bool updateAvailable = VersionComparer.IsNewer(latestTemplate, templateVersion);
            table.AddRow("Latest Template", updateAvailable
                ? $"[{GhaylConstants.WarningColor}]{latestTemplate} (update available)[/]"
                : $"[{GhaylConstants.SuccessColor}]{latestTemplate} (up to date)[/]");
        }

        // .NET SDK
        if (sdkOk)
        {
            table.AddRow(".NET SDK", $"v{sdkVersion}");
        }

        // Links
        table.AddRow("Documentation", $"[link={GhaylConstants.DocsUrl}]{GhaylConstants.DocsUrl}[/]");
        table.AddRow("Release Notes", $"[link={GhaylConstants.ReleaseNotesUrl}]{GhaylConstants.ReleaseNotesUrl}[/]");

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();

        return 0;
    }
}
