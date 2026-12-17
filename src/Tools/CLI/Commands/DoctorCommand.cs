using System.Net.NetworkInformation;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class DoctorCommand : AsyncCommand
{
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        AnsiConsole.MarkupLine($"[bold {GhaylConstants.AccentColor}]GhaylStack Doctor[/] — checking your development environment");
        AnsiConsole.WriteLine();

        var checks = new List<DoctorCheck>();

        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse(GhaylConstants.AccentColor))
            .StartAsync("Running checks...", async _ =>
            {
                checks.Add(await CheckDotNetSdkAsync(cancellationToken).ConfigureAwait(false));
                checks.Add(await CheckGitAsync(cancellationToken).ConfigureAwait(false));
                checks.Add(await CheckDockerAsync(cancellationToken).ConfigureAwait(false));
                checks.Add(await CheckGhaylTemplateAsync(cancellationToken).ConfigureAwait(false));
                checks.Add(CheckPorts());
            }).ConfigureAwait(false);

        // Render results
        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("Check")
            .AddColumn("Status")
            .AddColumn("Details");

        foreach (DoctorCheck check in checks)
        {
            string statusMarkup = check.Status switch
            {
                CheckStatus.Pass => $"[{GhaylConstants.SuccessColor}]PASS[/]",
                CheckStatus.Warn => $"[{GhaylConstants.WarningColor}]WARN[/]",
                CheckStatus.Fail => $"[{GhaylConstants.ErrorColor}]FAIL[/]",
                _ => "[dim]?[/]"
            };

            table.AddRow(check.Name, statusMarkup, check.Detail.EscapeMarkup());
        }

        AnsiConsole.Write(table);
        AnsiConsole.WriteLine();

        bool hasFailures = checks.Exists(c => c.Status == CheckStatus.Fail);
        bool hasWarnings = checks.Exists(c => c.Status == CheckStatus.Warn);

        if (!hasFailures && !hasWarnings)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.SuccessColor}]All checks passed. You're ready to go![/]");
        }
        else if (hasFailures)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.ErrorColor}]Some required tools are missing. Install them before continuing.[/]");
        }
        else
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.WarningColor}]Some optional checks need attention. See details above.[/]");
        }

        return hasFailures ? 1 : 0;
    }

    private static async Task<DoctorCheck> CheckDotNetSdkAsync(CancellationToken cancellationToken)
    {
        (bool ok, string version) = await ProcessRunner.CaptureAsync("dotnet", "--version", cancellationToken)
            .ConfigureAwait(false);

        if (!ok) return new(".NET SDK", CheckStatus.Fail, "Not found. Install from https://dotnet.microsoft.com");

        // Any SDK from 11 up builds the net11.0 solution; a newer major (11, 12, ...) is fine.
        string major = version.Split('.', 2)[0];
        bool supported = int.TryParse(major, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int majorVersion) && majorVersion >= 11;
        return new(".NET SDK", supported ? CheckStatus.Pass : CheckStatus.Fail,
            supported ? $"v{version}" : $"v{version} (requires .NET 11+)");
    }

    private static async Task<DoctorCheck> CheckGitAsync(CancellationToken cancellationToken)
    {
        (bool ok, string version) = await ProcessRunner.CaptureAsync("git", "--version", cancellationToken)
            .ConfigureAwait(false);

        return new("Git", ok ? CheckStatus.Pass : CheckStatus.Warn,
            ok ? version : "Not found. Install from https://git-scm.com");
    }

    private static async Task<DoctorCheck> CheckDockerAsync(CancellationToken cancellationToken)
    {
        (bool installed, string version) = await ProcessRunner.CaptureAsync("docker", "--version", cancellationToken)
            .ConfigureAwait(false);

        if (!installed)
            return new("Docker", CheckStatus.Fail, "Not found. Install from https://docker.com");

        (bool running, string os) = await ProcessRunner.CaptureAsync("docker", "version --format {{.Server.Os}}", cancellationToken)
            .ConfigureAwait(false);

        if (!running)
            return new("Docker", CheckStatus.Fail, "Cannot reach Docker Engine. Check docker info and the active context.");

        if (os != "linux") return new("Docker", CheckStatus.Fail, "Select a Linux container engine.");
        return new("Docker", CheckStatus.Pass, version.Split('\n')[0]);
    }

    private static async Task<DoctorCheck> CheckGhaylTemplateAsync(CancellationToken cancellationToken)
    {
        string? version = await NuGetClient.GetInstalledTemplateVersionAsync(cancellationToken)
            .ConfigureAwait(false);

        if (version is null)
            return new("GhaylStack Template", CheckStatus.Warn,
                $"Not installed. Run: dotnet new install {GhaylConstants.TemplatePackageId}");

        string detail = char.IsDigit(version[0]) ? $"v{version}" : version;
        return new("GhaylStack Template", CheckStatus.Pass, detail);
    }

    private static DoctorCheck CheckPorts()
    {
        int[] ports = [GhaylConstants.ApiHttpPort, GhaylConstants.ApiHttpsPort, GhaylConstants.AspireDashboardPort];
        var inUse = new List<int>();

        System.Net.IPEndPoint[] listeners;
        try
        {
            listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        }
        catch
        {
            return new("Ports", CheckStatus.Warn, "Could not inspect TCP listeners");
        }

        inUse.AddRange(ports.Where(port =>
            Array.Exists(listeners, endpoint => endpoint.Port == port)));

        if (inUse.Count == 0)
            return new("Ports", CheckStatus.Pass, $"All available ({string.Join(", ", ports)})");

        return new("Ports", CheckStatus.Warn, $"In use: {string.Join(", ", inUse)}");
    }

    private sealed record DoctorCheck(string Name, CheckStatus Status, string Detail);

    private enum CheckStatus { Pass, Warn, Fail }
}
