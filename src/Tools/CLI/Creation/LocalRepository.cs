using GhaylStack.CLI.Infrastructure;

namespace GhaylStack.CLI.Creation;

internal static class LocalRepository
{
    internal static async Task InitializeAsync(string root, string name, CancellationToken cancellationToken)
    {
        if (Path.Exists(Path.Combine(root, ".git")))
        {
            Terminal.Warn("An existing Git repository was left unchanged.");
            return;
        }

        Task<ProcessResult> Git(params string[] args) =>
            ProcessRunner.QueryAsync("git", args, cancellationToken, root);

        var init = await Git("init", "-b", "main").ConfigureAwait(false);
        if (!init.Success)
        {
            Terminal.Warn($"Git initialization failed. {init.Details}");
            return;
        }

        string local = $"src/Host/{name}.Api/{GhaylConstants.LocalSettings}";
        foreach (string file in new[] { local, GhaylConstants.DotEnv })
        {
            if (File.Exists(Path.Combine(root, file)) &&
                !(await Git("check-ignore", "-q", "--", file).ConfigureAwait(false)).Success)
            {
                Terminal.Warn($"Git could not verify the exclusion for {file}. Skipping staging and commit.");
                return;
            }
        }

        var add = await Git("add", "--", ".", ":(exclude,glob,icase)**/" + GhaylConstants.LocalSettings,
            ":(exclude,glob,icase)**/.env").ConfigureAwait(false);
        if (!add.Success)
        {
            Terminal.Warn("Git could not stage the source. Check the repository before committing manually.");
            return;
        }

        string development = $"src/Host/{name}.Api/{GhaylConstants.DevelopmentSettings}";
        var index = await Git("ls-files", "--cached", "-z").ConfigureAwait(false);
        VerifyContents(index, development, "staging area");

        var commit = await Git("commit", "-m", "Initial application source").ConfigureAwait(false);
        if (!commit.Success)
        {
            Terminal.Warn("Git initialized, but the initial commit failed. Check the local Git identity and commit manually.");
            return;
        }

        var tree = await Git("ls-tree", "-r", "--name-only", "-z", "HEAD").ConfigureAwait(false);
        VerifyContents(tree, development, "initial commit");
        Terminal.Write("Created a local Git repository and initial commit on main.");
    }

    private static void VerifyContents(ProcessResult result, string development, string location)
    {
        string[] paths = result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (!result.Success || paths.Any(IsPrivate))
        {
            throw new IOException($"Cannot verify private file exclusions in the Git {location}. Inspect it before sharing.");
        }

        if (!paths.Contains(development, StringComparer.Ordinal))
        {
            Terminal.Warn($"Missing {development} in the Git {location}. Check ignore rules.");
        }
    }

    private static bool IsPrivate(string path) =>
        path.Equals(GhaylConstants.DotEnv, StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(path).Equals(GhaylConstants.LocalSettings, StringComparison.OrdinalIgnoreCase);
}
