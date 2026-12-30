using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using GhaylStack.Framework.Web;
using Microsoft.Extensions.Hosting;

namespace Ghayl.ContractProbe;

internal static class Program
{
    private static readonly JsonSerializerOptions Output = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static async Task<int> Main(string[] args)
    {
        if (args is ["registrations"])
        {
            try
            {
                var registrations = HostRegistration.Inspect(await Console.In.ReadToEndAsync());
                Console.WriteLine(JsonSerializer.Serialize(registrations));
                return 0;
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
            {
                Console.Error.WriteLine("Review host assembly discovery before comparing the snapshot.");
                return 2;
            }
        }

        if (args.Length != 2 || args[0] is not ("routes" or "behavior"))
        {
            Console.Error.WriteLine("Usage: ContractProbe <routes|behavior> <output.json>");
            return 2;
        }

        // Run these profiles in separate processes. Platform-wide state in earlier
        // versions can otherwise affect a second host and invalidate the census.
        object report;
        var status = 0;
        try
        {
            if (args[0] == "routes")
            {
                report = await Routes.DescribeAsync();
            }
            else
            {
                var checks = await Checks.EvaluateAsync();
                report = checks;
                status = checks.Any(check => !check.Passed) ? 1 : 0;
            }

            var target = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllTextAsync(target, JsonSerializer.Serialize(report, Output) + "\n");
            return status;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"{args[0]} probe could not run: {ex.GetBaseException().GetType().Name}");
            Console.Error.WriteLine(ex.GetBaseException().StackTrace);
            return 2;
        }
    }
}

internal static class Platform
{
    // Compatibility adapters can change the product prefix during the transition.
    // Allow exactly one principal binding, preferring the current public name.
    internal static object? Invoke(string area, string verb, string feature, params object?[] arguments)
    {
        var candidates = typeof(GhaylPlatformOptions).Assembly.ExportedTypes
            .Where(type => type.Namespace == typeof(GhaylPlatformOptions).Namespace + area)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(method => method.Name.StartsWith(verb, StringComparison.Ordinal)
                && method.Name.EndsWith(feature, StringComparison.Ordinal)
                && method.GetParameters().Length == arguments.Length)
            .ToArray();
        var target = candidates.SingleOrDefault(method => method.Name == verb + "Ghayl" + feature)
                     ?? candidates.Single();
        try
        {
            return target.Invoke(null, arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    internal static IHostApplicationBuilder? Register(IHostApplicationBuilder? builder,
        Action<GhaylPlatformOptions>? callback = null) =>
        (IHostApplicationBuilder?)Invoke("", "Add", "Platform", builder, callback);
}
