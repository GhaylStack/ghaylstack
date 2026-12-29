using GhaylStack.CLI.Infrastructure;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class UpdateCommand : AsyncCommand
{
    public override async Task<int> ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        bool tool = await ApplyAsync("Global CLI", ["tool", "update", "-g", GhaylConstants.Tool],
            cancellationToken).ConfigureAwait(false);
        bool starter = await ApplyAsync("Starter", ["new", "install", GhaylConstants.Template],
            cancellationToken).ConfigureAwait(false);
        return tool && starter ? 0 : 1;
    }

    private static async Task<bool> ApplyAsync(string step, string[] arguments, CancellationToken cancellationToken)
    {
        Terminal.Write(step);
        var result = await ProcessRunner.StreamAsync(GhaylConstants.Dotnet, arguments, cancellationToken)
            .ConfigureAwait(false);
        if (result.Success)
        {
            Terminal.Write($"{step} updated.");
        }
        else
        {
            Terminal.Error($"{step} failed (exit {result.Code}). {result.Details}");
        }

        return result.Success;
    }
}
