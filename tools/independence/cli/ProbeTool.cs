// Compiled in a disposable test directory only. No dependencies or network access.
using System.Text.Json;

if (args is ["contracts", var assemblyPath, var sample])
{
    var assembly = System.Reflection.Assembly.LoadFrom(assemblyPath);
    const System.Reflection.BindingFlags flags =
        System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance |
        System.Reflection.BindingFlags.NonPublic;
    object? Call(string type, string function, object? instance, params object?[] arguments) =>
        assembly.GetType("GhaylStack.CLI.Infrastructure." + type, throwOnError: true)!
            .GetMethod(function, flags)!.Invoke(instance, arguments);

    bool Update(string? current, string? latest) =>
        (bool)Call("VersionComparer", "HasUpdate", null, current, latest)!;
    string? Last(string json) => (string?)Call("NuGetClient", "SelectVersion", null, json);
    if (!Update(null, "2.0.0") || Update("1.0.0", null) ||
        !Update("bad", "1.0.0") || Update("1.0.0+older", "1.0.0+newer") ||
        Update("2.0.0", "2.0.0-rc.2") || !Update("2.0.0-beta", "2.0.0") ||
        Update("2.0.0-rc.2", "2.0.0-rc.10") || !Update("2.0.0-alpha", "2.0.0-beta"))
    {
        return 81;
    }

    if (Last("""{"versions":["0.9.0","1.0.0","2.0.0-rc"]}""") != "1.0.0" ||
        Last("""{"versions":["0.9.0-b","1.0.0-rc"]}""") != "1.0.0-rc" ||
        Last("""{"versions":[]}""") is not null || Last("{}") is not null)
    {
        return 82;
    }

    object project = Call("LaunchProject", "Discover", null, sample)!;
    var ports = await (Task<HashSet<int>>)Call("LaunchProject", "RequiredPortsAsync", project, CancellationToken.None)!;
    if (!ports.SetEquals([5173, 5174, 5030, 7030, 15888, 8443]))
    {
        return 83;
    }

    using var stop = new CancellationTokenSource();
    var launch = (Task)Call("ProcessRunner", "StreamAsync", null, "dotnet", new[] { "short-wait" },
        stop.Token, sample, true)!;
    stop.CancelAfter(50);
    try
    {
        await launch;
        return 84;
    }
    catch (OperationCanceledException) when (stop.IsCancellationRequested)
    {
        return 0;
    }
}

if (args is ["short-wait"])
{
    await Task.Delay(350);
    return 0;
}

string tool = Path.GetFileNameWithoutExtension(Environment.ProcessPath)!;
string scenario = Environment.GetEnvironmentVariable("CASE_NAME")!;
string root = Environment.GetEnvironmentVariable("CASE_ROOT")!;
string version = Environment.GetEnvironmentVariable("CASE_VERSION")!;
string trace = Path.Combine(root, "trace.jsonl");
string marker = Path.Combine(root, "installed-" + scenario);
string cwd = Environment.CurrentDirectory;
File.AppendAllText(trace, JsonSerializer.Serialize(new { tool, args, cwd }) + "\n");

if (tool == "npm")
{
    return scenario == "npm-error" && cwd.EndsWith("admin") ? 9 : 0;
}

if (tool == "docker")
{
    Console.WriteLine(args[0] == "--version" ? "Docker test" : scenario == "windows" ? "windows" : "linux");
    return scenario == "engine-down" && args[0] == "info" ? 1 : 0;
}

if (tool != "dotnet")
{
    return 17;
}

switch (args)
{
    case ["--version"]:
        Console.WriteLine(scenario == "old-sdk" ? "10.0.1" : "11.0.101");
        return 0;
    case ["tool", "update", ..]:
        return scenario == "tool-error" ? 3 : 0;
    case ["new", "install", ..]:
        if (scenario == "template-error")
        {
            Console.Error.WriteLine("offline install failed");
            return 4;
        }

        File.WriteAllText(marker, "installed");
        return 0;
    case ["new", "uninstall"]:
        Console.WriteLine("Installed templates:");
        Console.WriteLine("   Example.Other\n      Version: 100.0.0");
        if (scenario == "false-mount")
        {
            Console.WriteLine($"   {root}\n      Templates:\n         GhaylStack Preview (ghaylstack-preview) C#");
        }
        else if (scenario == "mount")
        {
            Console.WriteLine($"   {root}\n      Templates:\n         GhaylStack (ghayl, ghaylstack) C#");
        }
        else if (scenario != "missing")
        {
            bool old = (scenario == "upgrade" || scenario == "template-error") && !File.Exists(marker);
            Console.WriteLine($"   ghaylstack.net.starterkit\n      Version: {(old ? "0.0.1" : version)}");
        }

        Console.WriteLine("   Another.Package\n      Version: 0.0.1");
        return 0;
    case ["new", "ghaylstack", ..]:
        if (scenario == "generator-error")
        {
            Console.Error.WriteLine("Generator [error] from isolated fixture.");
            return 7;
        }

        string name = Value("-n");
        string output = Value("-o");
        if (Path.GetRelativePath(root, output).StartsWith("..") || !Path.IsPathFullyQualified(output))
        {
            throw new InvalidOperationException("Test output escaped the scratch space.");
        }

        string api = "src/Host/" + name + ".Api/";
        void Put(string file, string content = "")
        {
            string target = Path.Combine(output, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, content);
        }

        if (scenario != "no-solution")
        {
            Put($"src/{name}.slnx");
        }

        Put($"{api}{name}.Api.csproj");
        Put(api + "appsettings.Development.json", "{}");
        if (Value("--aspire") == "true")
        {
            Put($"src/Host/{name}.AppHost/{name}.AppHost.csproj");
        }

        if (Value("--frontend") == "true")
        {
            Put("clients/admin/package.json", "{}");
            Put("clients/dashboard/package.json", "{}");
        }

        if (args.Contains("--mobile"))
        {
            Put("clients/mobile/package.json", "{}");
        }

        Put(".gitignore", scenario == "unsafe-git" ? ".env\n" : ".env\n**/appsettings.Development.local.json\n");
        Put(".dockerignore", scenario == "unsafe-docker" ? "" : "appsettings.Development.local.json\n");
        if (scenario != "no-env")
        {
            Put("deploy/docker/.env.example", "# keep\r\nUNRELATED=x=y\r\nJWT_SIGNING_KEY= # sample\r\n");
        }

        if (scenario == "existing")
        {
            Put(api + "appsettings.Development.local.json", "{}");
            Put("deploy/docker/.env", "# keep");
        }

        return 0;
    case ["run", ..]:
        if (scenario == "pipes")
        {
            Console.Error.WriteLine(new string('e', 150000));
            Console.WriteLine(new string('o', 150000));
        }

        Console.WriteLine("[test] stdout");
        Console.Error.WriteLine("[test] stderr");
        return 42;
    default:
        return 19;
}

string Value(string key) => args[Array.IndexOf(args, key) + 1];
