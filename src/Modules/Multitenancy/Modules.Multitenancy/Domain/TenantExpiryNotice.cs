namespace GhaylStack.Modules.Multitenancy.Domain;

public sealed class TenantExpiryNotice
{
    private TenantExpiryNotice() { }

    public Guid Id { get; private set; }
    public string TenantId { get; private set; } = string.Empty;
    public string NoticeType { get; private set; } = string.Empty;
    public DateTime ValidUptoUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static TenantExpiryNotice Record(string tenantId, string noticeType, DateTime validUptoUtc, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(noticeType);

        return new TenantExpiryNotice
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            NoticeType = noticeType,
            ValidUptoUtc = DateTime.SpecifyKind(validUptoUtc, DateTimeKind.Utc),
            CreatedAtUtc = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)
        };
    }
}

public static class TenantExpiryNoticeTypes
{
    public const string NearingExpiry = nameof(NearingExpiry);
    public const string EnteredGrace = nameof(EnteredGrace);
    public const string Expired = nameof(Expired);
}
