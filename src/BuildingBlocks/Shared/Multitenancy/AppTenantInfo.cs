using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Shared.Multitenancy;

public class AppTenantInfo : TenantInfo, IAppTenantInfo
{
    [SetsRequiredMembers]
    public AppTenantInfo() : this(string.Empty, string.Empty)
    {
    }

    [SetsRequiredMembers]
    public AppTenantInfo(string id, string identifier, string? name = null)
    {
        Id = id;
        Identifier = identifier;
        Name = name;
    }

    [SetsRequiredMembers]
    public AppTenantInfo(string id, string name, string? connectionString, string adminEmail, string? issuer = null)
        : this(id, id, name)
    {
        ConnectionString = connectionString ?? string.Empty;
        AdminEmail = adminEmail;
        Issuer = issuer;
        IsActive = true;
        ValidUpto = DateTime.UtcNow.AddMonths(1);
    }

    public string ConnectionString { get; set; } = string.Empty;
    public string AdminEmail { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime ValidUpto { get; set; }
    public string? Issuer { get; set; }
    public string? Plan { get; set; }
    public Dictionary<QuotaResource, long> QuotaLimits { get; set; } = [];

    string? IAppTenantInfo.ConnectionString
    {
        get => ConnectionString;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            ConnectionString = value;
        }
    }

    public void AddValidity(int months) => ValidUpto = ValidUpto.AddMonths(months);

    public void SetValidity(in DateTime validTill)
    {
        if (validTill <= ValidUpto)
        {
            throw new InvalidOperationException(UseArabic
                ? "يجب أن يكون تاريخ الانتهاء الجديد بعد التاريخ الحالي."
                : "The new expiry date must be later than the existing expiry date.");
        }

        ValidUpto = validTill;
    }

    public void Activate() => SetActive(true);

    public void Deactivate() => SetActive(false);

    private void SetActive(bool active)
    {
        if (string.Equals(Id, MultitenancyConstants.Root.Id, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(UseArabic
                ? "لا يمكن تغيير حالة تفعيل المستأجر الجذر."
                : "The root tenant's activation status cannot be changed.");
        }

        IsActive = active;
    }

    private static bool UseArabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
}
