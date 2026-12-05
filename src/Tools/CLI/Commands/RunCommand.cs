using System.ComponentModel;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

/// <summary>Runs a generated project by name or path, without requiring cd first.</summary>
public sealed class RunCommand : AsyncCommand<RunCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [Description("Project name or folder, e.g. FMS. Defaults to the current directory.")]
        [CommandArgument(0, "[path]")]
        public string? ProjectPath { get; init; }

        [Description("Show the selected project and command without starting services.")]
        [CommandOption("--dry-run")]
        [DefaultValue(false)]
        public bool DryRun { get; init; }
    }

    public override async Task<int> ExecuteAsync(
        CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string root;
        try
        {
            root = Path.GetFullPath(settings.ProjectPath ?? Directory.GetCurrentDirectory());
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            AnsiConsole.MarkupLine($"[red]Invalid project path: {ex.Message.EscapeMarkup()}[/]");
            return 1;
        }

        if (!Directory.Exists(root))
        {
            AnsiConsole.MarkupLine($"[red]Project directory does not exist: {root.EscapeMarkup()}[/]");
            AnsiConsole.MarkupLine("[dim]Run 'g run FMS' from the containing folder, or pass the full project path.[/]");
            return 1;
        }

        string hostRoot = Path.Combine(root, "src", "Host");
        if (!Directory.Exists(hostRoot))
        {
            AnsiConsole.MarkupLine($"[red]Not a generated GhaylStack project: {root.EscapeMarkup()}[/]");
            AnsiConsole.MarkupLine("[dim]Run from the generated project or pass its name/path.[/]");
            return 1;
        }

        // Resolve the real project in src/Host, not just the output directory name.
        // A user may generate a named project into a custom folder containing spaces.
        string[] hosts = FindHosts(hostRoot, "*.AppHost");
        bool aspire = hosts.Length > 0;
        if (!aspire)
            hosts = FindHosts(hostRoot, "*.Api");

        if (hosts.Length != 1)
        {
            AnsiConsole.MarkupLine($"[red]Expected one AppHost or API under {hostRoot.EscapeMarkup()}, found {hosts.Length}.[/]");
            AnsiConsole.MarkupLine("[dim]Check that project generation completed successfully.[/]");
            return 1;
        }

        string project = hosts[0];
        string windowsLauncher = Path.Combine(root, "run-local.ps1");
        bool useLauncher = aspire && OperatingSystem.IsWindows() && File.Exists(windowsLauncher);

        string dotnetArguments = $"run --project \"{project}\"";
        if (aspire)
            dotnetArguments += " --launch-profile https";

        string command = useLauncher
            ? $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{windowsLauncher}\""
            : $"dotnet {dotnetArguments}";

        AnsiConsole.MarkupLine($"[bold]Project:[/] {root.EscapeMarkup()}");
        AnsiConsole.MarkupLine($"[bold]Start:[/] {command.EscapeMarkup()}");

        if (settings.DryRun)
        {
            AnsiConsole.MarkupLine("[dim]Dry run; no services started.[/]");
            return 0;
        }

        if (!aspire)
            AnsiConsole.MarkupLine("[yellow]No Aspire AppHost. Start required external services and apply database migrations separately.[/]");

        try
        {
            return useLauncher
                ? await ProcessRunner.RunAsync(
                    "powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{windowsLauncher}\"",
                    root, cancellationToken: cancellationToken).ConfigureAwait(false)
                : await ProcessRunner.RunAsync(
                    "dotnet", dotnetArguments,
                    root, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException)
        {
            AnsiConsole.MarkupLine($"[red]Unable to start project: {ex.Message.EscapeMarkup()}[/]");
            return 1;
        }
    }

    private static string[] FindHosts(string hostRoot, string suffix)
    {
        return Directory.EnumerateDirectories(hostRoot, suffix, SearchOption.TopDirectoryOnly)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.csproj", SearchOption.TopDirectoryOnly))
            .Where(project => Path.GetFileNameWithoutExtension(project)
                .EndsWith(suffix[1..], StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }
}
