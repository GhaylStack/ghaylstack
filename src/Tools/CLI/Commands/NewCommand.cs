using System.ComponentModel;
using GhaylStack.CLI.Creation;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class NewCommand : AsyncCommand<NewCommand.Settings>
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1034",
        Justification = "Preserve the public command-specific nested settings contract for Spectre consumers.")]
    public sealed class Settings : CommandSettings
    {
        [CommandArgument(0, "[NAME]")]
        [Description("Project name, for example Acme.Shop.")]
        public string? Name { get; init; }

        [CommandOption("-o|--output <DIRECTORY>")]
        [Description("Use an empty or new directory.")]
        public string? Output { get; init; }

        [CommandOption("--no-aspire")]
        [Description("Omit the Aspire AppHost.")]
        public bool NoAspire { get; init; }

        [CommandOption("--no-frontend")]
        [Description("Omit both browser applications.")]
        public bool NoFrontend { get; init; }

        [CommandOption("--mobile")]
        [Description("Include the optional Expo client.")]
        public bool Mobile { get; init; }

        [CommandOption("--skip-install")]
        [Description("Leave web npm installation to the developer.")]
        public bool SkipInstall { get; init; }

        [CommandOption("--non-interactive")]
        [Description("Require a name and never prompt.")]
        public bool NonInteractive { get; init; }

        [CommandOption("--git <BOOL>")]
        [DefaultValue(true)]
        [Description("Initialize a local repository. Use --git false to skip.")]
        public bool InitGit { get; init; } = true;

        [CommandOption("--dry-run")]
        [Description("Validate and print the choices without creating files or running tools.")]
        public bool DryRun { get; init; }
    }

    public override async Task<int> ExecuteAsync(
        CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string? name = settings.Name;
        bool aspire = !settings.NoAspire;
        bool frontend = !settings.NoFrontend;
        if (name is null && !settings.NonInteractive)
        {
            name = await AskNameAsync(cancellationToken).ConfigureAwait(false);
            aspire = aspire && await ConfirmAsync("Include Aspire?", cancellationToken).ConfigureAwait(false);
            frontend = frontend && await ConfirmAsync("Include admin and dashboard?", cancellationToken)
                .ConfigureAwait(false);
        }

        if (ProjectNameValidator.Problem(name) is { } problem)
        {
            return Terminal.Error(problem);
        }

        string output = CreationPlan.ResolveOutput(settings.Output ?? name!);
        var plan = new CreationPlan(name!, output, aspire, frontend, settings.Mobile,
            frontend && !settings.SkipInstall, settings.InitGit);
        plan.Describe();
        if (settings.DryRun)
        {
            return 0;
        }

        return await plan.GenerateAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> AskNameAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            string name = await ReadAnswerAsync("Project name: ", cancellationToken).ConfigureAwait(false);
            if (ProjectNameValidator.Problem(name) is not { } problem)
            {
                return name;
            }

            Terminal.Warn(problem);
        }
    }

    private static async Task<bool> ConfirmAsync(string prompt, CancellationToken cancellationToken)
    {
        while (true)
        {
            string answer = await ReadAnswerAsync($"{prompt} [Y/n] ", cancellationToken).ConfigureAwait(false);
            switch (answer.Trim().ToUpperInvariant())
            {
                case "":
                case "Y":
                case "YES":
                    return true;
                case "N":
                case "NO":
                    return false;
                default:
                    Terminal.Warn("Enter yes or no.");
                    break;
            }
        }
    }

    private static async Task<string> ReadAnswerAsync(string prompt, CancellationToken cancellationToken)
    {
        Console.Write(prompt);
        return await Console.In.ReadLineAsync(cancellationToken).ConfigureAwait(false) ??
            throw new InvalidOperationException("Input ended. Provide a project name, for example g new Acme.Shop.");
    }
}
