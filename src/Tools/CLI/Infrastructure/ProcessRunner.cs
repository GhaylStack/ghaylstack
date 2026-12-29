using System.ComponentModel;
using System.Diagnostics;

namespace GhaylStack.CLI.Infrastructure;

internal sealed record ProcessResult(int Code, string Output, string Error)
{
    internal bool Success => Code == 0;

    internal string Details => string.IsNullOrWhiteSpace(Error)
        ? Output.Trim()
        : Error.Trim();
}

/// <summary>All starts use an explicit executable and leave the CLI working directory untouched.</summary>
internal static class ProcessRunner
{
    internal static Task<ProcessResult> QueryAsync(
        string tool, string[] arguments, CancellationToken cancellationToken,
        string? directory = null) =>
        ExecuteAsync(tool, arguments, directory, stream: false, launch: false, cancellationToken);

    internal static Task<ProcessResult> StreamAsync(
        string tool, string[] arguments, CancellationToken cancellationToken,
        string? directory = null, bool launch = false) =>
        ExecuteAsync(tool, arguments, directory, stream: true, launch, cancellationToken);

    internal static Task<ProcessResult> InstallWebAsync(string directory, CancellationToken cancellationToken) =>
        QueryAsync("npm", ["ci", "--no-audit", "--no-fund"], cancellationToken, directory);

    private static async Task<ProcessResult> ExecuteAsync(string tool, string[] arguments,
        string? directory, bool stream, bool launch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var process = new Process
            {
                StartInfo = StartInfo(tool, arguments, directory),
            };
            if (!process.Start())
            {
                return new(1, string.Empty, $"Could not start {tool}.");
            }

            // Drain both pipes from the start, including during graceful shutdown.
            var output = DrainAsync(process.StandardOutput, stream ? Console.Out : null, string.Empty);
            var error = DrainAsync(process.StandardError, stream ? Console.Error : null, "stderr: ");
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                await Task.WhenAll(output, error).WaitAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return new(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                await StopAsync(process, launch).ConfigureAwait(false);
                throw;
            }
        }
        catch (Win32Exception e)
        {
            return new(127, string.Empty, $"Cannot start {tool}. {e.Message}");
        }
        catch (IOException e)
        {
            return new(1, string.Empty, $"{tool} failed. {e.Message}");
        }
    }

    private static async Task<string> DrainAsync(StreamReader reader, TextWriter? writer, string prefix)
    {
        if (writer is null)
        {
            return await reader.ReadToEndAsync().ConfigureAwait(false);
        }

        while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            await writer.WriteLineAsync(prefix + Terminal.Plain(line)).ConfigureAwait(false);
        }

        return string.Empty;
    }

    private static async Task StopAsync(Process process, bool launch)
    {
        try
        {
            if (launch && !process.HasExited)
            {
                // The attached child receives the same console interrupt as g.
                using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try
                {
                    await process.WaitForExitAsync(grace.Token).ConfigureAwait(false);
                    return;
                }
                catch (OperationCanceledException) when (grace.IsCancellationRequested)
                {
                    // The launcher exhausted its grace period.
                }
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException)
        {
            // Exit and process-tree shutdown can race.
        }
        catch (Exception e) when (e is Win32Exception or AggregateException or NotSupportedException)
        {
            Terminal.Warn($"Check the launched process. {e.Message}");
        }
    }

    private static ProcessStartInfo StartInfo(string tool, string[] arguments, string? directory)
    {
        string path = Resolve(tool);
        var info = new ProcessStartInfo(path)
        {
            WorkingDirectory = directory ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (OperatingSystem.IsWindows() && path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            // npm.cmd is the sole batch entry point. Its arguments are fixed. No project
            // name, working directory or other user argument enters cmd's command text.
            info.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            info.Environment["GHAYL_NPM_SHIM"] = path;
            info.Arguments = "/d /v:off /s /c \"\"%GHAYL_NPM_SHIM%\" ci --no-audit --no-fund\"";
            return info;
        }

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        if (tool == "git")
        {
            // Respect the user's identity without inheriting redirects into a parent repository.
            foreach (string key in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE",
                "GIT_COMMON_DIR", "GIT_OBJECT_DIRECTORY", "GIT_ALTERNATE_OBJECT_DIRECTORIES",
                "GIT_NAMESPACE", "GIT_PREFIX", "GIT_QUARANTINE_PATH" })
            {
                info.Environment.Remove(key);
            }
        }

        return info;
    }

    private static string Resolve(string tool)
    {
        if (Path.IsPathFullyQualified(tool))
        {
            return tool;
        }

        string name = OperatingSystem.IsWindows() && !tool.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? tool + ".exe" : tool;
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string item in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string folder = item.Trim('"');
            if (!Path.IsPathFullyQualified(folder))
            {
                continue;
            }

            string file = Path.Combine(folder, name);
            if (File.Exists(file))
            {
                return file;
            }

            if (OperatingSystem.IsWindows() && tool == "npm")
            {
                string shim = Path.Combine(folder, "npm.cmd");
                if (File.Exists(shim))
                {
                    return shim;
                }
            }
        }

        throw new FileNotFoundException($"Cannot find {tool} on PATH.");
    }
}
