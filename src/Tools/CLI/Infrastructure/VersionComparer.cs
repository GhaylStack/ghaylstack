namespace GhaylStack.CLI.Infrastructure;

internal static class VersionComparer
{
    internal static bool HasUpdate(string? current, string? latest)
    {
        if (string.IsNullOrWhiteSpace(latest))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(current))
        {
            return true;
        }

        var installed = Split(current);
        var candidate = Split(latest);
        int order = candidate.Core.CompareTo(installed.Core);
        if (order != 0)
        {
            return order > 0;
        }

        if (candidate.Suffix.Length == 0 || installed.Suffix.Length == 0)
        {
            return installed.Suffix.Length > 0;
        }

        return string.CompareOrdinal(candidate.Suffix, installed.Suffix) > 0;
    }

    private static (Version Core, string Suffix) Split(string value)
    {
        string[] fields = value.Split('+', 2)[0].Split('-', 2);
        return (Version.TryParse(fields[0], out Version? core) ? core : new Version(),
            fields.Length > 1 ? fields[1] : string.Empty);
    }
}
