namespace GhaylStack.Framework.Core.Common;

public static class RedisKeyPrefix
{
    public const string ConfigurationKey = "CachingOptions:KeyPrefix";

    /// <summary>Validates the entire namespace before collapsing its trailing delimiters.</summary>
    public static string Normalize(string? configured)
    {
        if (string.IsNullOrEmpty(configured))
        {
            return string.Empty;
        }

        if (configured.Any(static character =>
            char.IsWhiteSpace(character) || char.IsControl(character) || character is '{' or '}'))
        {
            // Configuration values can contain sensitive data.
            throw new InvalidOperationException(
                $"{ConfigurationKey} cannot contain whitespace, control characters, or braces.");
        }

        string prefix = configured.TrimEnd(':');
        return prefix.Length == 0 ? string.Empty : prefix + ":";
    }
}
