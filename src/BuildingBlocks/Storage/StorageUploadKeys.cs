using System.Buffers;
using GhaylStack.Framework.Core;

namespace GhaylStack.Framework.Storage;

public static class StorageVisibilityRoot
{
    public const string Public = "public/";
    public const string Private = "private/";
}

public static partial class StorageUploadKeys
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

    private static bool IsIssuedName(string name) =>
        name.Length > 33 && name[32] == '_' &&
        name.AsSpan(0, 32).IndexOfAnyExcept(Hex) < 0 &&
        name.AsSpan(33).IndexOfAnyExcept(Safe) < 0;
}
