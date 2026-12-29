using System.Collections.Frozen;

namespace GhaylStack.Framework.Core.Localization;

public static class SupportedCultures
{
    public const string Default = "en-US";

    // Keep the existing persisted tags case-sensitive, including legacy pt-BR.
    public static readonly FrozenSet<string> Tags =
        new[] { Default, "ar-OM", "pt-BR" }.ToFrozenSet(StringComparer.Ordinal);
}
