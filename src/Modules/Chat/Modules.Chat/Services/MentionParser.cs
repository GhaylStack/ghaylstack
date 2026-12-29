using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace GhaylStack.Modules.Chat.Services;

public static partial class MentionParser
{
    [SuppressMessage("Design", "CA1034:Nested types should not be visible",
        Justification = "The public Parse contract returns MentionParser.Match and callers depend on its nested name.")]
    public readonly record struct Match(string Username, int StartIndex, int Length);

    public static IReadOnlyList<Match> Parse(string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return [];
        }

        var mentions = new List<Match>();
        foreach (var span in HandlePattern().EnumerateMatches(body))
        {
            var username = body.Substring(span.Index + 1, span.Length - 1);
            mentions.Add(new Match(username, span.Index, span.Length));
        }

        return mentions;
    }

    // The left boundary uses Unicode word characters. Handles themselves are ASCII.
    [GeneratedRegex(@"(?<!\w)@[a-zA-Z0-9_.-]+", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HandlePattern();
}
