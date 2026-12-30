namespace GhaylStack.Modules.Multitenancy.Domain;

public static class TenantExpiryNoticeTypes
{
    public const string NearingExpiry = nameof(NearingExpiry);
    public const string EnteredGrace = nameof(EnteredGrace);
    public const string Expired = nameof(Expired);
}

public sealed class TenantExpiryNotice
{
    private TenantExpiryNotice()
    {
        TenantId = string.Empty;
        NoticeType = string.Empty;
    }

    private TenantExpiryNotice(string tenantId, string noticeType, DateTime validUptoUtc, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(noticeType);

        Id = Guid.NewGuid();
        TenantId = tenantId;
        NoticeType = noticeType;

        // The stored expiry key uses the caller's wall-clock ticks, regardless of Kind.
        ValidUptoUtc = new DateTime(validUptoUtc.Ticks, DateTimeKind.Utc);
        CreatedAtUtc = new DateTime(nowUtc.Ticks, DateTimeKind.Utc);
    }

    public Guid Id { get; private set; }
    public string TenantId { get; private set; }
    public string NoticeType { get; private set; }
    public DateTime ValidUptoUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static TenantExpiryNotice Record(string tenantId, string noticeType, DateTime validUptoUtc, DateTime nowUtc)
    {
        return new TenantExpiryNotice(tenantId, noticeType, validUptoUtc, nowUtc);
    }
}
