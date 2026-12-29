using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Auditing;

namespace GhaylStack.Modules.Webhooks.Domain;

public sealed class WebhookSubscription : BaseEntity<Guid>
{
    private WebhookSubscription() { }

    [AuditIgnore]
    public string Url { get; private set; } = string.Empty;

    public string EventsCsv { get; private set; } = string.Empty;

    [AuditIgnore]
    public string? ProtectedSecret { get; private set; }

    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static WebhookSubscription Create(string url, string[] events, string? protectedSecret)
    {
        ArgumentNullException.ThrowIfNull(url);
        ArgumentNullException.ThrowIfNull(events);

        return new()
        {
            Id = Guid.CreateVersion7(),
            CreatedAtUtc = DateTime.UtcNow,
            Url = url,
            EventsCsv = string.Join(',', events),
            ProtectedSecret = protectedSecret,
            IsActive = true
        };
    }

    public void Deactivate() => IsActive = false;

    public string[] GetEvents() => ParseEvents(EventsCsv);

    public bool MatchesEvent(string eventType) => Accepts(EventsCsv, eventType);

    internal static string[] ParseEvents(string csv) =>
        csv.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    internal static bool Accepts(string csv, string eventType)
    {
        foreach (var token in csv.AsSpan().Split(','))
        {
            var name = csv.AsSpan(token).Trim();
            if (!name.IsEmpty && (name is "*" || name.Equals(eventType, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }
}
