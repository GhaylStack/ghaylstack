using System.Text;

namespace GhaylStack.Modules.Catalog.Domain;

internal static class CatalogName
{
    internal static (string Name, string Slug) Normalize(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        var slug = new StringBuilder(trimmed.Length);
        var separator = false;
        foreach (var symbol in trimmed.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(symbol))
            {
                separator = slug.Length > 0;
                continue;
            }

            if (separator)
            {
                slug.Append('-');
                separator = false;
            }

            slug.Append(Rune.ToLowerInvariant(symbol));
        }

        return (trimmed, slug.ToString());
    }
}
