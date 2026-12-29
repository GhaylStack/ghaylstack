using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;

if (args.Length != 2) return 2;
var directory = Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (context, requested) =>
{
    var location = Path.Combine(directory, requested.Name + ".dll");
    return File.Exists(location) ? context.LoadFromAssemblyPath(location) : null;
};
using var reference = JsonDocument.Parse(File.ReadAllBytes(args[1]));
var entries = reference.RootElement.GetProperty("contracts").EnumerateArray()
    .GroupBy(entry => (Project: entry.GetProperty("project").GetString()!,
        Type: entry.GetProperty("type").GetString()!, Method: entry.GetProperty("method").GetString()!));
var shape = new SortedSet<string>(StringComparer.Ordinal);
foreach (var entry in entries)
{
    var prefix = entry.Key.Project == "Modules.Multitenancy" ? "GhaylStack." : "GhaylStack.Framework.";
    var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(directory, prefix + entry.Key.Project + ".dll"));
    var owner = assembly.GetType(entry.Key.Type, throwOnError: true)!;
    var found = owner.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => m.Name == entry.Key.Method && m.IsDefined(typeof(ExtensionAttribute), false)).ToArray();
    if (!owner.IsPublic || found.Length != entry.Count()) throw new InvalidDataException(entry.Key.Method);
    foreach (var method in found)
    {
        var parameters = string.Join(", ", method.GetParameters().Select(p =>
            p.ParameterType + " " + p.Name + (p.HasDefaultValue
                ? " = " + (Convert.ToString(p.DefaultValue, CultureInfo.InvariantCulture) ?? "null") : "")));
        var generic = string.Join(", ", method.GetGenericArguments().Select(g =>
            g.Name + "/" + g.GenericParameterAttributes + "/" + string.Join("+", g.GetGenericParameterConstraints().Select(t => t.ToString()))));
        if (!shape.Add($"{assembly.FullName}|{owner.FullName}|{method.ReturnType}|{method.Name}<{generic}>({parameters})"))
            throw new InvalidDataException("Duplicate extension contract");
    }
}
if (shape.Count != 29) throw new InvalidDataException("Incomplete host API inventory");
Console.WriteLine(JsonSerializer.Serialize(shape));
return 0;
