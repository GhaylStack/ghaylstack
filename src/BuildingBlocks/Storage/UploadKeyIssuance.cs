#nullable enable

using System;
using System.Buffers;

namespace GhaylStack.Framework.Storage;

public static partial class StorageUploadKeys
{
    // Each row maps sixteen consecutive ASCII code units to their output.
    private const string IssuanceAsciiMap =
        "________________" + // 00-0F
        "________________" + // 10-1F
        "_____________-._" + // 20-2F
        "0123456789______" + // 30-3F
        "_ABCDEFGHIJKLMNO" + // 40-4F
        "PQRSTUVWXYZ_____" + // 50-5F
        "_abcdefghijklmno" + // 60-6F
        "pqrstuvwxyz_____";  // 70-7F

    // The distinct output characters are exactly the characters allowed unchanged.
    private static readonly SearchValues<char> IssuanceAllowedCharacters = SearchValues.Create(IssuanceAsciiMap);

    public static string NewKey<T>(string fileName) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        const int identifierLength = 32;
        const int separatorLength = 3; // Two slashes and one underscore.
        string folder = FolderFor<T>();
        int length = checked(UploadBasePath.Length + folder.Length + identifierLength + separatorLength + fileName.Length);

        return string.Create(length, (Folder: folder, FileName: fileName), static (destination, state) =>
        {
            UploadBasePath.AsSpan().CopyTo(destination);
            int offset = UploadBasePath.Length;
            destination[offset++] = '/';

            state.Folder.AsSpan().CopyTo(destination[offset..]);
            offset += state.Folder.Length;
            destination[offset++] = '/';

            if (!Guid.NewGuid().TryFormat(destination.Slice(offset, identifierLength), out _, "N"))
            {
                throw new InvalidOperationException("The upload identifier could not be formatted.");
            }

            offset += identifierLength;
            destination[offset++] = '_';
            int firstReplacement = FindIssuanceReplacement(state.FileName);
            WriteIssuanceFileName(destination[offset..], state.FileName, firstReplacement);
        });
    }

    public static string SanitizeFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        int firstReplacement = FindIssuanceReplacement(fileName);
        if (firstReplacement < 0)
        {
            return fileName;
        }

        return string.Create(fileName.Length, (Name: fileName, First: firstReplacement),
            static (destination, state) => WriteIssuanceFileName(destination, state.Name, state.First));
    }

    private static int FindIssuanceReplacement(string fileName) =>
        fileName.AsSpan().IndexOfAnyExcept(IssuanceAllowedCharacters);

    private static void WriteIssuanceFileName(Span<char> destination, ReadOnlySpan<char> fileName, int firstReplacement)
    {
        if (firstReplacement < 0)
        {
            fileName.CopyTo(destination);
            return;
        }

        fileName[..firstReplacement].CopyTo(destination);
        destination[firstReplacement] = '_';
        int start = firstReplacement + 1;
        ReadOnlySpan<char> suffix = fileName[start..];
        Span<char> output = destination.Slice(start, suffix.Length);
        for (int index = 0; index < suffix.Length; index++)
        {
            // Clamp non-ASCII units to the DEL entry, which also maps to '_'.
            int slot = Math.Min((int)suffix[index], IssuanceAsciiMap.Length - 1);
            output[index] = IssuanceAsciiMap[slot];
        }
    }
}
