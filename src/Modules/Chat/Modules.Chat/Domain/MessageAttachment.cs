using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Chat.Domain;

public sealed class MessageAttachment : BaseEntity<Guid>
{
    private MessageAttachment()
    {
        Url = string.Empty;
        ContentType = string.Empty;
        OriginalFileName = string.Empty;
    }

    public Guid MessageId { get; private set; }
    public Guid? FileAssetId { get; private set; }
    public string Url { get; private set; }
    public string ContentType { get; private set; }
    public string OriginalFileName { get; private set; }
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

        // The send handler resolves file metadata before the message records this snapshot.
        return new MessageAttachment
        {
            MessageId = messageId,
            FileAssetId = fileAssetId,
            Url = url,
            OriginalFileName = fileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Id = Guid.CreateVersion7()
        };
    }
}
