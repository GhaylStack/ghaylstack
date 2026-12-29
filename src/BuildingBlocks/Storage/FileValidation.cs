using GhaylStack.Framework.Shared.Storage;
using Microsoft.AspNetCore.StaticFiles;

namespace GhaylStack.Framework.Storage;

public enum FileType
{
    Image = 0,
    Document = 1,
    Pdf = 2
}

public sealed class FileValidationRules
{
    public IReadOnlyList<string> AllowedExtensions { get; init; } = [];

    public int MaxSizeInMB { get; init; } = 5;
}

public static class FileTypeMetadata
{
    private static readonly FileValidationRules Image = new()
    {
        AllowedExtensions = Array.AsReadOnly<string>([".jpg", ".jpeg", ".png", ".ico"])
    };

    private static readonly FileValidationRules Pdf = new()
    {
        AllowedExtensions = Array.AsReadOnly<string>([".pdf"]),
        MaxSizeInMB = 10
    };

    public static FileValidationRules GetRules(FileType type) => type switch
    {
        FileType.Image => Image,
        FileType.Pdf => Pdf,
        _ => throw new NotSupportedException("The requested file type is unsupported.")
    };
}

public static class FileSignatures
{
    /// <summary>Checks the format header. Full content inspection is a separate policy.</summary>
    public static bool Matches(string? extension, IReadOnlyList<byte>? data)
    {
        ReadOnlySpan<byte> header = extension?.ToUpperInvariant() switch
        {
            ".JPG" or ".JPEG" => [0xff, 0xd8, 0xff],
            ".PNG" => [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a],
            ".ICO" => [0, 0, 1, 0],
            ".PDF" => "%PDF-"u8,
            _ => []
        };

        if (header.IsEmpty || data is null || data.Count < header.Length)
        {
            return false;
        }

        for (var index = 0; index < header.Length; index++)
        {
            if (data[index] != header[index])
            {
                return false;
            }
        }

        return true;
    }
}

internal sealed record ValidatedUpload(string Key, byte[] Bytes, string ContentType)
{
    private static readonly FileExtensionContentTypeProvider Mappings = new();

    internal static string MimeType(string fileName) =>
        Mappings.TryGetContentType(fileName, out var type) ? type : "application/octet-stream";

    internal static ValidatedUpload Create<T>(FileUploadRequest request, FileType fileType) where T : class
    {
        ArgumentNullException.ThrowIfNull(request);
        var rules = FileTypeMetadata.GetRules(fileType);
        var name = request.FileName;
        var extension = Path.GetExtension(name);
        if (string.IsNullOrWhiteSpace(extension) ||
            !rules.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The file extension is missing or unsupported.");
        }

        var data = request.Data;
        var limit = rules.MaxSizeInMB * 1024 * 1024;
        if (data is null || data.Count > limit)
        {
            throw new InvalidOperationException("The file is missing or exceeds the size limit.");
        }

        // Validate and write the same snapshot even if a caller keeps its mutable request.
        var bytes = data.ToArray();
        if (bytes.Length > limit || !FileSignatures.Matches(extension, bytes))
        {
            throw new InvalidOperationException("The file header or size is invalid.");
        }

        var key = StorageUploadKeys.NewKey<T>(name);
        return new ValidatedUpload(key, bytes, MimeType(key));
    }
}
