#nullable enable

using System;

namespace GhaylStack.Framework.Storage;

public static partial class StorageUploadKeys
{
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
            WriteIssuanceFileName(destination[offset..], state.FileName);
        });
    }

    public static string SanitizeFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        int prefixLength = 0;
        while (prefixLength < fileName.Length && IsAllowedIssuanceCharacter(fileName[prefixLength]))
        {
            prefixLength++;
        }

        if (prefixLength == fileName.Length)
        {
            return fileName;
        }

        return string.Create(fileName.Length, (Name: fileName, Prefix: prefixLength), static (destination, state) =>
        {
            state.Name.AsSpan(0, state.Prefix).CopyTo(destination);
            destination[state.Prefix] = '_';
            int suffix = state.Prefix + 1;
            WriteIssuanceFileName(destination[suffix..], state.Name.AsSpan(suffix));
        });
    }

    private static void WriteIssuanceFileName(Span<char> destination, ReadOnlySpan<char> fileName)
    {
        for (int index = 0; index < fileName.Length; index++)
        {
            char value = fileName[index];
            destination[index] = IsAllowedIssuanceCharacter(value) ? value : '_';
        }
    }

    private static bool IsAllowedIssuanceCharacter(char value) =>
        char.IsAsciiLetterOrDigit(value) || value is '.' or '_' or '-';
}
