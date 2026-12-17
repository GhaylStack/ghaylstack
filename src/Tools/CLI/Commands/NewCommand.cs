using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using GhaylStack.CLI.Infrastructure;
using Spectre.Console;
using Spectre.Console.Cli;

namespace GhaylStack.CLI.Commands;

public sealed class NewCommand : AsyncCommand<NewCommand.Settings>
{
    public sealed class Settings : CommandSettings
    {
        [Description("Project name (e.g., MyApp). Used for solution, namespaces, and folder names.")]
        [CommandArgument(0, "[name]")]
        public string? Name { get; init; }

        [Description("Output directory. Defaults to ./<name>.")]
        [CommandOption("-o|--output")]
        public string? Output { get; init; }

        [Description("Exclude the .NET Aspire AppHost project.")]
        [CommandOption("--no-aspire")]
        [DefaultValue(false)]
        public bool NoAspire { get; init; }

        [Description("Exclude the React admin + dashboard client apps.")]
        [CommandOption("--no-frontend")]
        [DefaultValue(false)]
        public bool NoFrontend { get; init; }

        [Description("Include the native Expo mobile application.")]
        [CommandOption("--mobile")]
        public bool Mobile { get; init; }

        [Description("Skip 'npm ci' for the React apps after scaffolding.")]
        [CommandOption("--skip-install")]
        [DefaultValue(false)]
        public bool SkipInstall { get; init; }

        [Description("Skip interactive prompts and use defaults.")]
        [CommandOption("--non-interactive")]
        [DefaultValue(false)]
        public bool NonInteractive { get; init; }

        [Description("Initialize a git repository in the output directory.")]
        [CommandOption("--git")]
        [DefaultValue(true)]
        public bool InitGit { get; init; }

        [Description("Show what would be created without actually creating anything.")]
        [CommandOption("--dry-run")]
        [DefaultValue(false)]
        public bool DryRun { get; init; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);

        PrintBanner();

        // 1. Gather inputs (interactive or from arguments)
        string name = await ResolveNameAsync(settings, cancellationToken).ConfigureAwait(false);

        string? validationError = ProjectNameValidator.Validate(name);
        if (validationError is not null)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.ErrorColor}]{validationError.EscapeMarkup()}[/]");
            return 1;
        }

        bool aspire = await ResolveAspireAsync(settings, cancellationToken).ConfigureAwait(false);

        bool frontend = await ResolveFrontendAsync(settings, cancellationToken).ConfigureAwait(false);


        // Run the same read-only destination checks during preview and creation.
        string output;
        try
        {
            output = Path.GetFullPath(settings.Output ?? name);
            bool isFile = File.Exists(output);
            if (isFile ||
                (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()))
            {
                string warning = isFile
                    ? $"A file already exists at '{output.EscapeMarkup()}'."
                    : $"Directory '{output.EscapeMarkup()}' already exists and is not empty.";
                AnsiConsole.MarkupLine($"[{GhaylConstants.WarningColor}]{warning}[/]");
                AnsiConsole.MarkupLine($"[{GhaylConstants.ErrorColor}]Choose a new directory with --output.[/]");
                return 1;
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.ErrorColor}]Cannot inspect destination. Check the path and permissions or choose another --output directory.[/]");
            return 1;
        }

        // 3. Print summary
        PrintSummary(name, aspire, frontend, output, settings);

        if (settings.DryRun)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.DimColor}]Dry run — no files were created.[/]");
            return 0;
        }

        // 4. Ensure template is installed
        if (!await EnsureTemplateInstalledAsync(cancellationToken).ConfigureAwait(false))
            return 1;

        // 5. Scaffold project
        int result = await ScaffoldProjectAsync(name, aspire, frontend, settings.Mobile, output, cancellationToken).ConfigureAwait(false);
        if (result != 0)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.ErrorColor}]Scaffolding failed. Check the output above for errors.[/]");
            return 1;
        }

        // 6. Generate per-project dev secrets + a ready-to-run docker-compose .env
        if (!GenerateDevSecrets(name, output)) return 1;
        bool dockerEnvReady = GenerateDockerEnv(output);

        // 7. Install frontend dependencies (npm ci in both React apps)
        if (frontend && !settings.SkipInstall)
        {
            await InstallFrontendAsync(output, cancellationToken).ConfigureAwait(false);
        }

        // 8. Initialize git (after files settle, so the initial commit is complete)
        if (settings.InitGit)
        {
            await InitGitRepoAsync(output, cancellationToken).ConfigureAwait(false);
        }

        // 9. Check for CLI updates (non-blocking, best-effort)
        if (Environment.GetEnvironmentVariable("GHAYL_NO_UPDATE_CHECK") != "1")
            await CheckForUpdatesAsync(cancellationToken).ConfigureAwait(false);

        // 10. Print next steps
        PrintNextSteps(name, output, aspire, frontend, settings.Mobile, settings.SkipInstall, dockerEnvReady);

        return 0;
    }

    private static void PrintBanner()
    {
        AnsiConsole.Write(new FigletText("Ghayl").Color(Color.DodgerBlue1));
        AnsiConsole.MarkupLine("[bold]GhaylStack .NET Starter Kit[/]");
        AnsiConsole.WriteLine();
    }

    private static async Task<string> ResolveNameAsync(Settings settings, CancellationToken cancellationToken)
    {
        if (settings.Name is not null) return settings.Name;

        if (settings.NonInteractive)
            throw new InvalidOperationException("Project name is required in non-interactive mode. Pass it as: g new <name>");

        return await new TextPrompt<string>($"[{GhaylConstants.AccentColor}]Project name:[/]")
            .Validate(input =>
            {
                string? error = ProjectNameValidator.Validate(input);
                return error is null
                    ? ValidationResult.Success()
                    : ValidationResult.Error(error);
            })
            .ShowAsync(AnsiConsole.Console, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> ResolveAspireAsync(Settings settings, CancellationToken cancellationToken)
    {
        if (settings.NoAspire) return false;
        if (settings.NonInteractive || settings.Name is not null) return true;

        return await new ConfirmationPrompt($"[{GhaylConstants.AccentColor}]Include .NET Aspire AppHost?[/]")
            { DefaultValue = true }
            .ShowAsync(AnsiConsole.Console, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<bool> ResolveFrontendAsync(Settings settings, CancellationToken cancellationToken)
    {
        if (settings.NoFrontend) return false;
        if (settings.NonInteractive || settings.Name is not null) return true;

        return await new ConfirmationPrompt($"[{GhaylConstants.AccentColor}]Include the React admin + dashboard apps?[/]")
            { DefaultValue = true }
            .ShowAsync(AnsiConsole.Console, cancellationToken).ConfigureAwait(false);
    }

    private static void PrintSummary(string name, bool aspire, bool frontend, string output, Settings settings)
    {
        AnsiConsole.WriteLine();

        string mode = settings.DryRun ? " [yellow](dry run)[/]" : "";
        AnsiConsole.MarkupLine($"[bold]Creating project:[/] {name.EscapeMarkup()}{mode}");
        AnsiConsole.MarkupLine($"  [{GhaylConstants.DimColor}]Aspire:[/]    {(aspire ? "yes" : "no")}");
        AnsiConsole.MarkupLine($"  [{GhaylConstants.DimColor}]Frontend:[/]  {(frontend ? "yes (admin + dashboard)" : "no")}");
        AnsiConsole.MarkupLine($"  [{GhaylConstants.DimColor}]Mobile:[/]    {(settings.Mobile ? "yes (Expo, manual install)" : "no")}");
        AnsiConsole.MarkupLine($"  [{GhaylConstants.DimColor}]Web npm:[/]   {(frontend && !settings.SkipInstall ? "npm ci" : "skip")}");
        AnsiConsole.MarkupLine($"  [{GhaylConstants.DimColor}]Git init:[/]  {(settings.InitGit ? "yes" : "no")}");
        AnsiConsole.MarkupLine($"  [{GhaylConstants.DimColor}]Output:[/]    {output.EscapeMarkup()}");
        AnsiConsole.WriteLine();
    }

    private static async Task<bool> EnsureTemplateInstalledAsync(CancellationToken cancellationToken)
    {
        // Keep newer templates and local folder installations intact.
        string minimumTemplate = CliVersion.Current;
        string? installed = await NuGetClient.GetInstalledTemplateVersionAsync(cancellationToken)
            .ConfigureAwait(false);

        if (installed == "local") return true;
        if (installed is not null && !VersionComparer.IsNewer(minimumTemplate, installed)) return true;

        string package = $"{GhaylConstants.TemplatePackageId}@{minimumTemplate}";

        AnsiConsole.MarkupLine(installed is null
            ? $"[{GhaylConstants.WarningColor}]GhaylStack template not found. Installing {package.EscapeMarkup()}...[/]"
            : $"[{GhaylConstants.WarningColor}]GhaylStack template v{installed.EscapeMarkup()} is older than this CLI. Installing {package.EscapeMarkup()}...[/]");

        await ProcessRunner.RunAsync("dotnet", $"new install {package}", cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        // Verify by version, not exit code (workload warnings can make it non-zero).
        string? nowInstalled = await NuGetClient.GetInstalledTemplateVersionAsync(cancellationToken)
            .ConfigureAwait(false);
        bool ok = nowInstalled is not null
            && (nowInstalled == "local" || !VersionComparer.IsNewer(minimumTemplate, nowInstalled));

        if (!ok)
        {
            AnsiConsole.MarkupLine($"[{GhaylConstants.ErrorColor}]Failed to install the template. Run manually:[/] dotnet new install {package.EscapeMarkup()}");
        }

        return ok;
    }

    private static async Task<int> ScaffoldProjectAsync(
        string name, bool aspire, bool frontend, bool mobile, string output, CancellationToken cancellationToken)
    {
        (int exitCode, string log) = await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse(GhaylConstants.AccentColor))
            .StartAsync("Scaffolding project...", async _ =>
            {
                string aspireFlag = aspire ? "true" : "false";
                string frontendFlag = frontend ? "true" : "false";
                List<string> args = ["new", GhaylConstants.TemplateShortName, "-n", name, "-o", output,
                    "--aspire", aspireFlag, "--frontend", frontendFlag, "--skipRestore", "true"];
                if (mobile) args.AddRange(["--mobile", "true"]);
                var result = await ProcessRunner.RunQuietAsync("dotnet", args, cancellationToken).ConfigureAwait(false);
                if (result.exitCode != 0) return result;
                return File.Exists(Path.Combine(output, "src", $"{name}.slnx"))
                    ? result
                    : (1, "The expected solution was not generated.");
            }).ConfigureAwait(false);

        if (exitCode != 0 && log.Length > 0)
        {
            // The scaffold runs quietly; on failure show what dotnet new said.
            foreach (string line in log.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                AnsiConsole.MarkupLine($"  [{GhaylConstants.ErrorColor}]{line.TrimEnd().EscapeMarkup()}[/]");
        }

        return exitCode;
    }

    private static async Task InitGitRepoAsync(string output, CancellationToken cancellationToken)
    {
        if (Directory.Exists(Path.Combine(output, ".git")))
            return;

        await AnsiConsole.Status()
            .Spinner(Spinner.Known.Dots)
            .SpinnerStyle(Style.Parse(GhaylConstants.AccentColor))
            .StartAsync("Initializing git repository...", async _ =>
            {
                await ProcessRunner.RunAsync("git", "init", output, showOutput: false, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                // Force the initial branch to main on every git version via symbolic-ref on the
                // unborn HEAD, regardless of the user's configured default-branch setting.
                await ProcessRunner.RunAsync("git", "symbolic-ref HEAD refs/heads/main", output, showOutput: false, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                // Explicit exclusions protect the initial index even if local Git ignore rules differ.
                await ProcessRunner.RunAsync("git", "add -A -- . :(exclude)deploy/docker/.env :(exclude)**/appsettings.Development.local.json", output, showOutput: false, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
                await ProcessRunner.RunAsync("git", "commit -m \"Initial project from GhaylStack .NET Starter Kit\"", output, showOutput: false, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }).ConfigureAwait(false);
    }

    private static async Task InstallFrontendAsync(string output, CancellationToken cancellationToken)
    {
        foreach (string app in (string[])["admin", "dashboard"])
        {
            string appDir = Path.Combine(output, "clients", app);
            if (!Directory.Exists(appDir)) continue;

            await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .SpinnerStyle(Style.Parse(GhaylConstants.AccentColor))
                .StartAsync($"Installing {app} dependencies (npm ci)...", async _ =>
                {
                    try
                    {
                        int code = await RunNpmAsync("ci --no-audit --no-fund", appDir, cancellationToken)
                            .ConfigureAwait(false);
                        if (code != 0)
                            AnsiConsole.MarkupLine($"[{GhaylConstants.WarningColor}]npm ci failed for clients/{app}. Run it manually before 'npm run dev'.[/]");
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
                    {
                        AnsiConsole.MarkupLine($"[{GhaylConstants.WarningColor}]npm not found — skipped clients/{app}. Install Node.js, then run 'npm ci' there.[/]");
                    }
                }).ConfigureAwait(false);
        }
    }

    // npm is a batch shim (npm.cmd) on Windows, so it can't be launched directly via
    // CreateProcess (UseShellExecute=false); route it through cmd.exe there.
    private static Task<int> RunNpmAsync(string args, string workingDirectory, CancellationToken cancellationToken)
    {
        return OperatingSystem.IsWindows()
            ? ProcessRunner.RunAsync("cmd.exe", $"/c npm {args}", workingDirectory, showOutput: false, cancellationToken: cancellationToken)
            : ProcessRunner.RunAsync("npm", args, workingDirectory, showOutput: false, cancellationToken: cancellationToken);
    }

    // Keep per-project material out of tracked settings and the Docker build context.
    private static bool GenerateDevSecrets(string name, string output)
    {
        const string localSettings = "appsettings.Development.local.json";
        foreach (string ignoreFile in new[] { ".gitignore", ".dockerignore" })
        {
            string path = Path.Combine(output, ignoreFile);
            if (File.Exists(path) && File.ReadLines(path).Any(line =>
                line.Trim() == localSettings || line.Trim() == "**/" + localSettings)) continue;
            AnsiConsole.MarkupLine($"[red]This template lacks the local signing-key exclusion in {ignoreFile}. Install the matching template and regenerate in an empty directory.[/]");
            return false;
        }

        string key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        string file = Path.Combine(output, "src", "Host", $"{name}.Api", localSettings);
        using FileStream stream = CreatePrivateFile(file);
        JsonSerializer.Serialize(stream, new { JwtOptions = new { SigningKey = key } });
        return true;
    }

    private static FileStream CreatePrivateFile(string path)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        return new FileStream(path, options);
    }

    // Generate deploy/docker/.env from .env.example with strong random secrets so compose
    // works without hand-filling 8 secrets; .env is git-ignored so the initial commit skips them.
    private static bool GenerateDockerEnv(string output)
    {
        string dockerDir = Path.Combine(output, "deploy", "docker");
        string examplePath = Path.Combine(dockerDir, ".env.example");
        string envPath = Path.Combine(dockerDir, ".env");
        if (!File.Exists(examplePath) || File.Exists(envPath)) return false;

        var overrides = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["JWT_SIGNING_KEY"] = GenerateSecret(48),
            ["SEED_ADMIN_PASSWORD"] = GenerateSecret(20),
            ["HANGFIRE_USERNAME"] = "admin",
            ["HANGFIRE_PASSWORD"] = GenerateSecret(20),
            ["POSTGRES_PASSWORD"] = GenerateSecret(24),
            ["REDIS_PASSWORD"] = GenerateSecret(24),
            ["RUSTFS_ACCESS_KEY"] = "rustfsadmin",
            ["RUSTFS_SECRET_KEY"] = GenerateSecret(24),
            // Local-working defaults: the compose stack publishes these host ports.
            ["GHAYL_API_URL"] = "http://localhost:8080",
            ["GHAYL_ADMIN_URL"] = "http://localhost:8081",
            ["GHAYL_DASHBOARD_URL"] = "http://localhost:8082",
            ["GHAYL_S3_PUBLIC_URL"] = "http://localhost:9000"
        };

        string[] lines = File.ReadAllLines(examplePath);
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.TrimStart().StartsWith('#', StringComparison.Ordinal)) continue;
            int eq = line.IndexOf('=', StringComparison.Ordinal);
            if (eq <= 0) continue;
            string key = line[..eq];
            if (overrides.TryGetValue(key, out string? value))
                lines[i] = $"{key}={value}";
        }

        using var writer = new StreamWriter(CreatePrivateFile(envPath));
        foreach (string line in lines) writer.WriteLine(line);
        return true;
    }

    // Strong, connection-string-safe secret: guaranteed upper/lower/digit/special,
    // drawn from an unambiguous alphabet (no 0/O/1/l/I, no quotes or ; + / = chars).
    private static string GenerateSecret(int length)
    {
        const string upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        const string lower = "abcdefghijkmnpqrstuvwxyz";
        const string digit = "23456789";
        const string special = "-_.!";
        string all = upper + lower + digit + special;

        var chars = new char[length];
        chars[0] = upper[RandomNumberGenerator.GetInt32(upper.Length)];
        chars[1] = lower[RandomNumberGenerator.GetInt32(lower.Length)];
        chars[2] = digit[RandomNumberGenerator.GetInt32(digit.Length)];
        chars[3] = special[RandomNumberGenerator.GetInt32(special.Length)];
        for (int i = 4; i < length; i++)
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];

        // Fisher-Yates shuffle so the guaranteed-class chars aren't always first.
        for (int i = length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);
    }

    private static async Task CheckForUpdatesAsync(CancellationToken cancellationToken)
    {
        try
        {
            string? latest = await NuGetClient.GetLatestVersionAsync(
                GhaylConstants.CliPackageId, cancellationToken).ConfigureAwait(false);

            string currentVersion = typeof(NewCommand).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

            if (VersionComparer.IsNewer(latest, currentVersion))
            {
                AnsiConsole.WriteLine();
                AnsiConsole.MarkupLine($"[{GhaylConstants.WarningColor}]A newer version of GhaylStack CLI is available: {latest} (current: {currentVersion})[/]");
                AnsiConsole.MarkupLine($"[{GhaylConstants.DimColor}]Run 'g update' to upgrade.[/]");
            }
        }
        catch
        {
            // Update check is best-effort — never block project creation
        }
    }

    private static void PrintNextSteps(string name, string output, bool aspire, bool frontend, bool mobile, bool skipInstall, bool dockerEnvReady)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[{GhaylConstants.SuccessColor}]Project created successfully![/]").RuleStyle(GhaylConstants.SuccessColor));
        AnsiConsole.WriteLine();

        string runProject = aspire
            ? $"src/Host/{name}.AppHost"
            : $"src/Host/{name}.Api";

        var tree = new Tree($"[bold {GhaylConstants.AccentColor}]Next Steps[/]");
        tree.AddNode($"[bold]g run[/] \"{output.EscapeMarkup()}\"");
        tree.AddNode($"[dim]Manual start:[/] [bold]cd[/] \"{output.EscapeMarkup()}\"");
        tree.AddNode($"[bold]dotnet run[/] --project {runProject.EscapeMarkup()} --launch-profile https");

        if (aspire)
        {
            tree.AddNode("Open the dashboard URL printed by Aspire.");
            if (frontend)
                tree.AddNode($"[{GhaylConstants.DimColor}]Aspire launches the admin + dashboard apps automatically.[/]");
        }
        else if (frontend)
        {
            tree.AddNode("[bold]cd[/] clients/admin && [bold]npm run dev[/]      [dim](→ http://localhost:5173)[/]");
            tree.AddNode("[bold]cd[/] clients/dashboard && [bold]npm run dev[/]  [dim](→ http://localhost:5174)[/]");
        }

        if (frontend && skipInstall)
            tree.AddNode($"[{GhaylConstants.WarningColor}]Run 'npm ci' in clients/admin and clients/dashboard first.[/]");


        if (dockerEnvReady)
            tree.AddNode($"[{GhaylConstants.DimColor}]Self-host:[/]        cd deploy/docker && docker compose up -d --build  [{GhaylConstants.DimColor}](secrets pre-generated in .env)[/]");

        tree.AddNode($"[{GhaylConstants.DimColor}]Documentation:[/]    {GhaylConstants.DocsUrl}");

        if (mobile)
            tree.AddNode("Mobile: cd clients/mobile, set EXPO_PUBLIC_API_URL, then npm ci and npm start");

        AnsiConsole.Write(tree);
        AnsiConsole.WriteLine();
    }
}
