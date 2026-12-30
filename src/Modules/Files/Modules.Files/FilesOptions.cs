namespace GhaylStack.Modules.Files;

public sealed class FilesOptions
{
    public int UploadUrlTtlMinutes { get; set; } = 15;

    public int DownloadUrlTtlMinutes { get; set; } = 5;

    public int OrphanRetentionMinutes { get; set; } = 60;

    public int SoftDeleteRetentionDays { get; set; } = 30;

    public int LegacyKeyMigrationBatchSize { get; set; } = 100;

    public Dictionary<string, FileCategoryOptions> Categories
    {
        get;
        set => field = new(value, StringComparer.OrdinalIgnoreCase);
    } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class FileCategoryOptions
{
    public List<string> AllowedExtensions { get; set; } = [];

    public long MaxBytes { get; set; }
}
