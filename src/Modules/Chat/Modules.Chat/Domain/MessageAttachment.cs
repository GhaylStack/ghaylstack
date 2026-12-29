using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class MessageAttachment : BaseEntity<Guid>
{
    private MessageAttachment()
    {
    }

    public Guid MessageId { get; private set; }
    public Guid? FileAssetId { get; private set; }
    public string Url { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }

    internal static MessageAttachment Create(
        Guid messageId,
        Guid? fileAssetId,
        string url,
        string contentType,
        string fileName,
        long sizeBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        return new MessageAttachment
        {
            Id = Guid.CreateVersion7(),
            MessageId = messageId,
            FileAssetId = fileAssetId,
            OriginalFileName = fileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Url = url
        };
    }
}
