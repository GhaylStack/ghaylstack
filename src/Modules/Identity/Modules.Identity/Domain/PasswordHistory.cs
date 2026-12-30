using System.Text.Json.Serialization;

namespace GhaylStack.Modules.Identity.Domain;

public class PasswordHistory
{
    private PasswordHistory(string userId, string passwordHash, DateTime createdAt)
    {
        UserId = userId;
        PasswordHash = passwordHash;
        CreatedAt = createdAt;
    }

    public int Id { get; init; }

    [JsonIgnore]
    public string UserId { get; private set; }

    [JsonIgnore]
    public string PasswordHash { get; private set; }

    public DateTime CreatedAt { get; private set; }

    [JsonIgnore]
    public GhaylUser? User { get; init; }

    /// <summary>Stores an opaque result from the credential service for later reuse checks.</summary>
    public static PasswordHistory Create(string userId, string passwordHash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        return new PasswordHistory(userId, passwordHash, DateTime.UtcNow);
    }
}
