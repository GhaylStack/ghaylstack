using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class InfoCommand : AsyncCommand
{
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        Terminal.Write($"CLI: {CliVersion.Current}");
        var installed = await TemplateInventory.ReadAsync(cancellationToken).ConfigureAwait(false);
        Terminal.Write($"Installed starter: {installed.Label}");
        var sdk = await ProcessRunner.QueryAsync(GhaylConstants.Dotnet, ["--version"], cancellationToken)
            .ConfigureAwait(false);
        Terminal.Write($".NET SDK: {(sdk.Success ? sdk.Output.Trim() : "unknown")}");
        Terminal.Write($"Documentation: {GhaylConstants.Docs}");
        Terminal.Write($"Release notes: {GhaylConstants.Releases}");

        var tool = NuGetClient.LatestAsync(GhaylConstants.Tool, cancellationToken);
        var template = NuGetClient.LatestAsync(GhaylConstants.Template, cancellationToken);
        await Task.WhenAll(tool, template).ConfigureAwait(false);
        PrintLatest("CLI", CliVersion.Current, await tool.ConfigureAwait(false));
        PrintLatest("starter", installed.Local ? null : installed.Version, await template.ConfigureAwait(false));
        return 0;
    }

    private static void PrintLatest(string label, string? current, string? latest)
    {
        string hint = current is not null && VersionComparer.HasUpdate(current, latest)
            ? " (update available)" : string.Empty;
        Terminal.Write($"Latest {label}: {latest ?? "unknown"}{hint}");
    }
}
