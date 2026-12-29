namespace GhaylStack.Framework.Caching;

public sealed class CachingOptions
{
    public string Redis { get; set; } = string.Empty;
    public string KeyPrefix { get; set; } = string.Empty;
    public bool? EnableSsl { get; set; }
    public TimeSpan DefaultExpiration { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan DefaultLocalCacheExpiration { get; set; } = TimeSpan.FromMinutes(2);
    public int MaximumKeyLength { get; set; } = 1024;
    public long MaximumPayloadBytes { get; set; } = 1_048_576;
}
