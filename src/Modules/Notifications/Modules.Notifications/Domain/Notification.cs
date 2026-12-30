using System;
using System.Text.Json;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Notifications.Domain;

public sealed class Notification : AggregateRoot<Guid>
{
    private Notification()
    {
    }

    public string UserId { get; private set; } = string.Empty;
    public string Type { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string? Body { get; private set; }
    public string? Link { get; private set; }
    public string Source { get; private set; } = string.Empty;
    public string MetadataJson { get; private set; } = "{}";
    public DateTime? ReadAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static Notification Create(
        string userId,
        string type,
        string title,
        string? body,
        string? link,
        string source,
        object? metadata,
        Guid? deliveryId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);

        string snapshot = metadata is null ? "{}" : JsonSerializer.Serialize(metadata);

        return new Notification
        {
            Id = deliveryId ?? Guid.CreateVersion7(),
            UserId = userId,
            Type = type,
            Title = title,
            Body = body,
            Link = link,
            Source = source,
            MetadataJson = snapshot,
            CreatedAtUtc = DateTime.UtcNow
        };
    }

    public void MarkRead()
    {
        ReadAtUtc ??= DateTime.UtcNow;
    }
}
