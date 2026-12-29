using System.ComponentModel;
using System.Globalization;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class RunCommand : AsyncCommand<RunCommand.Settings>
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034",
        Justification = "Preserve the public command-specific nested settings contract for Spectre consumers.")]
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[PATH]")]
        [Description("Generated project root, defaulting to the current directory.")]
        public string? ProjectPath { get; init; }

        [CommandOption("--dry-run")]
        [Description("Print the selected launch command without probing ports or starting processes.")]
        public bool DryRun { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var project = LaunchProject.Discover(settings.ProjectPath ?? Environment.CurrentDirectory);
        var (tool, arguments) = project.Command();
        Terminal.Write($"Project: {project.DirectoryPath}");
        Terminal.Write($"Start: {tool} {string.Join(' ', arguments.Select(Terminal.Quote))}");
        if (project.AppHost is null)
        {
            Terminal.Warn("API only. Provide external services and apply migrations separately.");
        }

        if (settings.DryRun)
        {
            return 0;
        }

        var ports = await project.RequiredPortsAsync(cancellationToken).ConfigureAwait(false);
        var listeners = await PortCatalog.ReadAsync(ports, cancellationToken).ConfigureAwait(false);
        if (listeners is null)
        {
            Terminal.Warn(PortCatalog.InspectionHint);
        }
        else if (listeners.Count != 0)
        {
            foreach (var conflict in listeners.OrderBy(pair => pair.Key))
            {
                string number = conflict.Key.ToString(CultureInfo.InvariantCulture);
                Terminal.Error($"Port {number} is occupied{conflict.Value}. Check your running services.");
            }

            return 1;
        }

        var result = await ProcessRunner.StreamAsync(tool, arguments, cancellationToken,
            project.DirectoryPath, launch: true).ConfigureAwait(false);
        return result.Error.Length != 0 ? Terminal.Error(result.Error) : result.Code;
    }
}
