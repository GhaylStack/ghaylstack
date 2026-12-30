#nullable enable

namespace GhaylStack.Framework.Core.Common;

/// <summary>Preserves the configured Redis namespace and its internal delimiters.</summary>
public static class RedisKeyPrefix
{
    /// <summary>The configuration path for the application cache prefix.</summary>
    public const string ConfigurationKey = "CachingOptions:KeyPrefix";

    /// <summary>Returns an empty namespace or a prefix ending in one colon.</summary>
    /// <exception cref="InvalidOperationException">The prefix contains a prohibited character.</exception>
    public static string Normalize(string? configured)
    {
        if (string.IsNullOrEmpty(configured))
        {
            return string.Empty;
        }

        var value = configured.AsSpan();
        if (HasProhibitedCharacter(value))
        {
            throw new InvalidOperationException(
                ConfigurationKey + " cannot contain whitespace, control characters, or braces.");
        }

        int bodyLength = value.LastIndexOfAnyExcept(':') + 1;
        if (bodyLength == 0)
        {
            return string.Empty;
        }

        if (bodyLength == value.Length)
        {
            return configured + ":";
        }

        int length = bodyLength + 1;
        return length == value.Length ? configured : configured[..length];
    }

    private static bool HasProhibitedCharacter(ReadOnlySpan<char> value)
    {
        // Every character from '!' through 'z' is safe. The next character is '{'.
        int start = value.IndexOfAnyExceptInRange('!', 'z');
        if (start < 0)
        {
            return false;
        }

        // Check the remaining text using the runtime's Unicode classifications.
        foreach (char character in value[start..])
        {
            if (character is '{' or '}' || char.IsControl(character) || char.IsWhiteSpace(character))
            {
                return true;
            }
        }

        return false;
    }
}
