using System.Globalization;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class DoctorCommand : AsyncCommand
{
    private const string Manager = "docker";

    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        Terminal.Write("Check | Status | Details");
        var sdk = await ProcessRunner.QueryAsync(GhaylConstants.Dotnet, ["--version"], cancellationToken)
            .ConfigureAwait(false);
        bool supported = sdk.Success &&
            int.TryParse(sdk.Output.Trim().Split('.', 2)[0], CultureInfo.InvariantCulture, out int major) && major >= 11;
        Report(".NET SDK", supported, true, supported ? sdk.Output.Trim() :
            $"Install .NET SDK 11 or newer. {sdk.Details}");

        var git = await ProcessRunner.QueryAsync("git", ["--version"], cancellationToken).ConfigureAwait(false);
        Report("Git", git.Success, false, git.Success ? git.Output.Trim() : "Optional. Install Git for source control.");

        bool docker = await DockerAsync(cancellationToken).ConfigureAwait(false);
        var inventory = await TemplateInventory.ReadAsync(cancellationToken).ConfigureAwait(false);
        Report("Starter", inventory.Found, false,
            inventory.Found ? inventory.Label : $"Run dotnet new install {GhaylConstants.Template}.");

        bool available = await CheckPortsAsync(cancellationToken).ConfigureAwait(false);
        bool passed = supported && docker;
        bool clean = git.Success && inventory.Found && available;
        Terminal.Write(passed ? Conclusion(clean) : "FAIL. Resolve the required checks and run g doctor again.");
        return passed ? 0 : 1;
    }

    private static string Conclusion(bool clean) =>
        clean ? "PASS. Development checks passed." : "WARN. Required checks passed. Review the warnings above.";

    private static async Task<bool> DockerAsync(CancellationToken cancellationToken)
    {
        var cli = await ProcessRunner.QueryAsync(Manager, ["--version"], cancellationToken).ConfigureAwait(false);
        Report("Docker CLI", cli.Success, true, cli.Success ? cli.Output.Trim() : "Install Docker with Linux containers.");
        if (!cli.Success)
        {
            Report("Docker Engine", false, true, "Docker CLI is unavailable.");
            return false;
        }

        var engine = await ProcessRunner.QueryAsync(Manager, ["info", "--format", "{{.OSType}}"], cancellationToken)
            .ConfigureAwait(false);
        bool linux = engine.Success && engine.Output.Trim().Equals("linux", StringComparison.OrdinalIgnoreCase);
        Report("Docker Engine", linux, true, linux ? "Linux containers" :
            "Start the Docker Engine and switch to Linux containers.");
        return linux;
    }

    private static async Task<bool> CheckPortsAsync(CancellationToken cancellationToken)
    {
        HashSet<int> ports = [5030, 7030, 15888];
        var listeners = await PortCatalog.ReadAsync(ports, cancellationToken).ConfigureAwait(false);
        if (listeners is null)
        {
            Report("Ports", false, false, PortCatalog.InspectionHint);
            return false;
        }

        foreach (int port in ports)
        {
            bool busy = listeners.TryGetValue(port, out string? owner);
            Report($"Port {port}", !busy, false, busy ? $"Occupied{owner}" : "Available");
        }

        return listeners.Count == 0;
    }

    private static void Report(string check, bool passed, bool required, string details)
    {
        string failure = required ? "FAIL" : "WARN";
        string status = passed ? "PASS" : failure;
        Terminal.Write($"{check} | {status} | {details}");
    }
}
