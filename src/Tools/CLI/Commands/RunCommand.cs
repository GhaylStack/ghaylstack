using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.Json;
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

        try
        {
            return await RunAsync(root, settings.DryRun, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return 130;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException or NetworkInformationException)
        {
            AnsiConsole.MarkupLine($"[red]Unable to start project: {ex.Message.EscapeMarkup()}[/]");
            return 1;
        }
    }

    private static async Task<int> RunAsync(string root, bool dryRun, CancellationToken cancellationToken)
    {
        string hostRoot = Path.Combine(root, "src", "Host");
        if (!Directory.Exists(hostRoot))
        {
            AnsiConsole.MarkupLine($"[red]Not a generated GhaylStack project: {root.EscapeMarkup()}[/]");
            AnsiConsole.MarkupLine("[dim]Run from the generated project or pass its name/path.[/]");
            return 1;
        }

        // Match the generated solution and API, even when the output folder was renamed.
        string[] solutions = Directory.GetFiles(Path.Combine(root, "src"), "*.slnx");
        if (solutions.Length != 1)
            throw new InvalidOperationException("Expected one generated solution in src.");

        string name = Path.GetFileNameWithoutExtension(solutions[0]);
        string Project(string suffix) => Path.Combine(hostRoot, name + suffix, name + suffix + ".csproj");
        string api = Project(".Api");
        string appHost = Project(".AppHost");
        bool aspire = File.Exists(appHost);
        if (!File.Exists(api) || Directory.GetDirectories(hostRoot, "*.AppHost").Length != (aspire ? 1 : 0))
            throw new InvalidOperationException("Missing API or ambiguous AppHost. Check the generated projects in src/Host.");

        string project = aspire ? appHost : api;
        string windowsLauncher = Path.Combine(root, "run-local.ps1");
        bool useLauncher = aspire && OperatingSystem.IsWindows() && File.Exists(windowsLauncher);
        var start = new ProcessStartInfo(useLauncher ? "powershell.exe" : "dotnet")
        {
            WorkingDirectory = root,
            UseShellExecute = false
        };
        string[] arguments = useLauncher
            ? ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", windowsLauncher]
            : ["run", "--project", project, "--launch-profile", "https"];
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        string command = start.FileName + " " + string.Join(" ", arguments.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a));

        // Keep redirected paths and the copyable command intact at narrow console widths.
        Console.WriteLine($"Project: {root}");
        Console.WriteLine($"Start: {command}");
        if (dryRun) return 0;

        if (!aspire)
            AnsiConsole.MarkupLine("[yellow]No Aspire AppHost. Start external services and apply migrations separately.[/]");

        var ports = new HashSet<int>();
        AddPorts(api, ports);
        if (aspire)
        {
            AddPorts(appHost, ports);
            if (Directory.Exists(Path.Combine(root, "clients", "admin"))) ports.Add(5173);
            if (Directory.Exists(Path.Combine(root, "clients", "dashboard"))) ports.Add(5174);
        }

        var busy = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Select(endpoint => endpoint.Port).Intersect(ports).ToArray();
        foreach (int port in busy)
            await ReportListenerAsync(port, cancellationToken).ConfigureAwait(false);
        if (busy.Length != 0) return 1;

        return await StartAsync(start, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> StartAsync(ProcessStartInfo start, CancellationToken cancellationToken)
    {
        // The launcher inherits Ctrl+C. Stay attached while npm or Aspire shuts down.
        cancellationToken.ThrowIfCancellationRequested();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        void OnCancel(object? sender, ConsoleCancelEventArgs args)
        {
            args.Cancel = true;
            stopping.Cancel();
        }

        Console.CancelKeyPress += OnCancel;
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Launcher failed to start.");
            try
            {
                await process.WaitForExitAsync(stopping.Token).ConfigureAwait(false);
                return process.ExitCode;
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                AnsiConsole.WriteLine("Waiting for the local launcher to stop...");
                try
                {
                    await process.WaitForExitAsync(CancellationToken.None)
                        .WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    AnsiConsole.WriteLine("The launcher is still running. Stopping its process tree.");
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { return 130; }
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
                return 130;
            }
        }
        finally
        {
            Console.CancelKeyPress -= OnCancel;
        }
    }

    private static void AddPorts(string project, HashSet<int> ports)
    {
        string path = Path.Combine(Path.GetDirectoryName(project)!, "Properties", "launchSettings.json");
        if (!File.Exists(path)) return; // A custom project can omit a launch profile.
        using var settings = JsonDocument.Parse(File.ReadAllBytes(path),
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!settings.RootElement.TryGetProperty("profiles", out var profiles)
            || !profiles.TryGetProperty("https", out var profile)) return;

        void AddUrls(JsonElement value)
        {
            foreach (string url in (value.GetString() ?? "").Split(';', StringSplitOptions.TrimEntries))
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Port > 0) ports.Add(uri.Port);
        }

        if (profile.TryGetProperty("applicationUrl", out var urls)) AddUrls(urls);
        if (!profile.TryGetProperty("environmentVariables", out var variables)) return;
        foreach (var item in variables.EnumerateObject().Where(item =>
            item.Name.StartsWith("ASPIRE_", StringComparison.Ordinal)
            && item.Name.EndsWith("_ENDPOINT_URL", StringComparison.Ordinal)))
            AddUrls(item.Value);
    }

    private static async Task ReportListenerAsync(int port, CancellationToken cancellationToken)
    {
        AnsiConsole.WriteLine($"Port {port} is occupied. Verify the owner before stopping any application.");
        // Only the numeric port enters the diagnostic command. Never print process command lines.
        var unix = OperatingSystem.IsLinux() ? ("ss", $"-Hltnp sport = :{port}") : ("lsof", $"-nP -iTCP:{port} -sTCP:LISTEN");
        (string tool, string arguments) = OperatingSystem.IsWindows()
            ? ("powershell.exe", "-NoProfile -Command \"$env:PSModulePath = (Join-Path $PSHOME 'Modules') + ';' + $env:PSModulePath; " +
                $"Get-NetTCPConnection -State Listen -LocalPort {port} | ForEach-Object {{ Get-Process -Id $_.OwningProcess }} | Select-Object Id,ProcessName\"")
            : unix;
        var (ok, owners) = await ProcessRunner.CaptureAsync(tool, arguments, cancellationToken).ConfigureAwait(false);
        AnsiConsole.WriteLine(ok && owners.Length > 0 ? owners : $"Check permissions and inspect the listener with {tool}.");
    }
}
