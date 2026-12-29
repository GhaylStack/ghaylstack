namespace GhaylStack.CLI.Infrastructure;

/// <summary>Keep paths, diagnostics and external text outside the markup renderer.</summary>
internal static class Terminal
{
    internal static void Write(string text) => Console.WriteLine(Plain(text));

    internal static void Warn(string text) => Console.Error.WriteLine($"Warning: {Plain(text)}");

    internal static int Error(string text)
    {
        Console.Error.WriteLine($"Error: {Plain(text)}");
        return 1;
    }

    internal static string Plain(string text) => text.Replace('\x1b', '?').Replace('\x9b', '?');

    // Display arguments for PowerShell on Windows and the POSIX shell elsewhere.
    // Child processes receive the original strings via ArgumentList.
    internal static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.All(c => char.IsLetterOrDigit(c) || "-_./:".Contains(c, StringComparison.Ordinal) ||
            (OperatingSystem.IsWindows() && c == '\\')))
        {
            return argument;
        }

        if (argument.IndexOfAny(['"', '$', '\x60', '\\', '!']) == -1 ||
            (OperatingSystem.IsWindows() && argument.IndexOfAny(['"', '$', '\x60']) == -1))
        {
            return $"\"{argument}\"";
        }

        string apostrophe = OperatingSystem.IsWindows() ? "''" : "'\\''";
        return "'" + argument.Replace("'", apostrophe, StringComparison.Ordinal) + "'";
    }
}
