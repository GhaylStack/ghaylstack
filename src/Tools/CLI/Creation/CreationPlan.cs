using GhaylStack.CLI.Infrastructure;

namespace GhaylStack.CLI.Creation;

internal sealed record CreationPlan(string Name, string Output, bool Aspire, bool Frontend,
    bool Mobile, bool InstallWeb, bool InitGit)
{
    private static string Choice(bool enabled) => enabled ? "true" : "false";

    internal void Describe()
    {
        Terminal.Write($"Name: {Name}");
        Terminal.Write($"Aspire: {Choice(Aspire)}");
        Terminal.Write($"Frontend: {Choice(Frontend)}");
        Terminal.Write($"Mobile: {Choice(Mobile)}");
        Terminal.Write($"Web npm install: {Choice(InstallWeb)}");
        Terminal.Write($"Git: {Choice(InitGit)}");
        Terminal.Write($"Output: {Output}");
    }

    internal static string ResolveOutput(string requested)
    {
        if (string.IsNullOrWhiteSpace(requested) || requested.Any(char.IsControl))
        {
            throw new ArgumentException("Provide a valid directory with --output.", nameof(requested));
        }

        string absolute = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requested));
        DirectoryInfo? folder = new(absolute);
        while (folder is not null)
        {
            if (OperatingSystem.IsWindows())
            {
                CheckWindowsName(folder);
            }

            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(folder.FullName);
            }
            catch (Exception e) when (e is DirectoryNotFoundException or FileNotFoundException)
            {
                folder = folder.Parent;
                continue;
            }

            if ((attributes & FileAttributes.Directory) == 0)
            {
                throw new IOException($"'{folder.FullName}' is a file. Choose another directory with --output.");
            }

            if (folder.FullName == absolute && folder.EnumerateFileSystemInfos().Any())
            {
                throw new IOException($"'{absolute}' is not empty. Choose a different directory with --output.");
            }

            if (folder.FullName == absolute && (attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Use --output with a directory that is not a symbolic link.");
            }

            return absolute;
        }

        throw new IOException($"Cannot access the destination '{absolute}'. Check --output.");
    }

    private static void CheckWindowsName(DirectoryInfo folder)
    {
        string part = folder.Name;
        if (folder.Parent is not null &&
            (part.EndsWith(' ', StringComparison.Ordinal) || part.EndsWith('.', StringComparison.Ordinal) ||
             part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
             ProjectNameValidator.IsDevice(part.Split('.', 2)[0].AsSpan())))
        {
            throw new IOException("Invalid Windows directory name. Select another path with --output.");
        }
    }

    internal async Task<int> GenerateAsync(CancellationToken cancellationToken)
    {
        if (!await TemplateInventory.EnsureAsync(cancellationToken).ConfigureAwait(false))
        {
            return 1;
        }

        // The target may have changed while the template was installed.
        ResolveOutput(Output);
        string[] options = ["new", "ghaylstack", "-n", Name, "-o", Output,
            "--aspire", Choice(Aspire), "--frontend", Choice(Frontend), "--skipRestore", "true"];
        if (Mobile)
        {
            options = [.. options, "--mobile", "true"];
        }

        var result = await ProcessRunner.StreamAsync(GhaylConstants.Dotnet, options, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Success)
        {
            return Terminal.Error($"Template generation failed (exit {result.Code}). {result.Details}");
        }

        string solution = Path.Combine(Output, "src", Name + ".slnx");
        if (!File.Exists(solution))
        {
            return Terminal.Error($"The template did not generate '{solution}'. Check the installed starter.");
        }

        bool docker = await DevelopmentFiles.PrepareAsync(Output, Name, cancellationToken).ConfigureAwait(false);
        if (InstallWeb)
        {
            await InstallClientAsync(GhaylConstants.Admin, cancellationToken).ConfigureAwait(false);
            await InstallClientAsync(GhaylConstants.Dashboard, cancellationToken).ConfigureAwait(false);
        }

        if (InitGit)
        {
            await LocalRepository.InitializeAsync(Output, Name, cancellationToken).ConfigureAwait(false);
        }

        PrintNextSteps(docker);
        if (Environment.GetEnvironmentVariable("GHAYL_NO_UPDATE_CHECK") != "1")
        {
            string? latest = await NuGetClient.LatestAsync(GhaylConstants.Tool, cancellationToken).ConfigureAwait(false);
            if (VersionComparer.HasUpdate(CliVersion.Current, latest))
            {
                Terminal.Write($"CLI {latest} is available. Run g update to install it.");
            }
        }

        return 0;
    }

    private async Task InstallClientAsync(string client, CancellationToken cancellationToken)
    {
        string folder = Path.Combine(Output, client);
        if (Directory.Exists(folder))
        {
            var result = await ProcessRunner.InstallWebAsync(folder, cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                return;
            }
        }

        Terminal.Warn($"Could not install {client}. Check Node.js and npm, then run npm ci in {Terminal.Quote(folder)}.");
    }

    private void PrintNextSteps(bool docker)
    {
        Terminal.Write($"Created {Name}.");
        Terminal.Write($"g run {Terminal.Quote(Output)}");
        string host = Name + (Aspire ? ".AppHost" : ".Api");
        string project = Path.Combine(Output, "src", "Host", host, host + ".csproj");
        Terminal.Write($"Manual start: dotnet run --project {Terminal.Quote(project)} --launch-profile https");
        if (!Aspire)
        {
            Terminal.Write("Start external services and apply migrations separately before starting the API.");
        }

        if (Frontend)
        {
            if (!InstallWeb)
            {
                Terminal.Write("Run npm ci in both clients/admin and clients/dashboard before starting.");
            }

            Terminal.Write(Aspire
                ? "Aspire starts the admin and dashboard web applications."
                : "Run npm run dev in clients/admin (5173) and clients/dashboard (5174).");
        }

        if (Mobile)
        {
            Terminal.Write("In clients/mobile, run npm ci, set EXPO_PUBLIC_API_URL to an API reachable from the device, then run npx expo start.");
        }

        if (docker)
        {
            Terminal.Write("For Docker, review deploy/docker/.env privately and run docker compose up -d in deploy/docker.");
        }

        Terminal.Write($"Documentation: {GhaylConstants.Docs}");
    }
}
