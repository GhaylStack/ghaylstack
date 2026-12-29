namespace GhaylStack.CLI.Infrastructure;

internal static class ProjectNameValidator
{
    private static readonly HashSet<string> Keywords = new(
        ("abstract as base bool break byte case catch char checked class const continue " +
         "decimal default delegate do double else enum event explicit extern false finally " +
         "fixed float for foreach goto if implicit in int interface internal is lock long " +
         "namespace new null object operator out override params private protected public " +
         "readonly ref return sbyte sealed short sizeof stackalloc static string struct " +
         "switch this throw true try typeof uint ulong unchecked unsafe ushort using " +
         "virtual void volatile while").Split(' '), StringComparer.Ordinal);

    private static readonly HashSet<string> Conflicts = new(StringComparer.OrdinalIgnoreCase)
    {
        "GhaylStack", "Ghayl", "System", "Microsoft", "NuGet",
    };

    internal static string? Problem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "A project name is required. Try g new Acme.Shop.";
        }

        if (name.Length > 128 || !char.IsAsciiLetter(name[0]) ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
        {
            return "Use up to 128 ASCII letters, digits, periods, underscores or hyphens. Start with a letter.";
        }

        if (name.EndsWith('.', StringComparison.Ordinal) || name.Contains("..", StringComparison.Ordinal))
        {
            return "A project name cannot end in a period or contain consecutive periods.";
        }

        return Keywords.Contains(name) || Conflicts.Contains(name) || IsDevice(name.AsSpan())
            ? $"The project name '{name}' is reserved. Try Acme.Shop."
            : null;
    }

    internal static bool IsDevice(ReadOnlySpan<char> name)
    {
        if (name.Length == 3)
        {
            return name.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                   name.Equals("NUL", StringComparison.OrdinalIgnoreCase);
        }

        return name.Length == 4 && name[3] is >= '1' and <= '9' &&
               (name[..3].Equals("COM", StringComparison.OrdinalIgnoreCase) ||
                name[..3].Equals("LPT", StringComparison.OrdinalIgnoreCase));
    }
}
