namespace GhaylStack.Modules.Files.Services.Uploads;

internal static class PendingUploadName
{
    private const int SegmentLimit = 255;
    private const int SubmittedLimit = 260;

    internal static string ForStorage(string submittedName, Guid assetId)
    {
        var leaf = StorageKeyBuilder.Sanitize(submittedName);
        if (leaf.Length <= SegmentLimit)
        {
            return leaf;
        }

        if (submittedName.Length > SubmittedLimit || assetId == Guid.Empty)
        {
            throw UploadBoundary.Denied();
        }

        var dot = submittedName.LastIndexOf('.', StringComparison.Ordinal);
        var suffixLength = submittedName.Length - dot;
        if (dot <= 0 || suffixLength is < 2 or >= SegmentLimit)
        {
            throw UploadBoundary.Denied();
        }

        // Check the original characters before discarding the overflow stem.
        foreach (var c in submittedName.AsSpan(0, dot))
        {
            if (c is '/' or '\\' or ':' || char.IsControl(c))
            {
                throw UploadBoundary.Denied();
            }
        }

        foreach (var c in submittedName.AsSpan(dot + 1))
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
            {
                throw UploadBoundary.Denied();
            }
        }

        // The asset directory provides isolation even if only one hex digit fits.
        var stem = assetId.ToString("N");
        var count = Math.Min(stem.Length, SegmentLimit - suffixLength);
        return string.Concat(stem.AsSpan(0, count), submittedName.AsSpan(dot));
    }
}
