using System.Buffers;
using GhaylStack.Framework.Core;

namespace GhaylStack.Framework.Storage;

public static class StorageVisibilityRoot
{
    public const string Public = "public/";
    public const string Private = "private/";
}

public static class StorageUploadKeys
{
    public const string UploadBasePath = "uploads";

    private static readonly SearchValues<char> Hex = SearchValues.Create("0123456789abcdef");
    private static readonly SearchValues<char> Safe = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-");

    public static string FolderFor<T>() where T : class
    {
        var alias = StoredNameAttribute.For(typeof(T));
        return string.Create(alias.Length, alias, static (buffer, name) =>
        {
            for (var i = 0; i < name.Length; i++)
            {
                var letter = char.ToLowerInvariant(name[i]);
                buffer[i] = char.IsAsciiLetterOrDigit(letter) ? letter : '_';
            }
        });
    }

    public static string SanitizeFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return string.Create(fileName.Length, fileName, static (buffer, name) =>
        {
            for (var i = 0; i < name.Length; i++)
            {
                buffer[i] = IsNameCharacter(name[i]) ? name[i] : '_';
            }
        });
    }

    public static string NewKey<T>(string fileName) where T : class =>
        $"{UploadBasePath}/{FolderFor<T>()}/{Guid.NewGuid():N}_{SanitizeFileName(fileName)}";

    /// <summary>Recognizes an issued name. Callers still have to establish ownership.</summary>
    public static bool IsUploadOf<T>(string? storedValue) where T : class
    {
        if (!StoragePath.TryParse(storedValue, out var key, out _))
        {
            return false;
        }

        var parts = key.Split('/');
        return parts.Length >= 3 && parts[^3] == UploadBasePath &&
            parts[^2] == FolderFor<T>() && IsIssuedName(parts[^1]);
    }

    private static bool IsNameCharacter(char value) =>
        char.IsAsciiLetterOrDigit(value) || value is '.' or '-' or '_';

    private static bool IsIssuedName(string name) =>
        name.Length > 33 && name[32] == '_' &&
        name.AsSpan(0, 32).IndexOfAnyExcept(Hex) < 0 &&
        name.AsSpan(33).IndexOfAnyExcept(Safe) < 0;
}
