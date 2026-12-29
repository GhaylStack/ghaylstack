using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using Mediator;

namespace GhaylStack.Modules.Chat.Features.v1.Internal;

internal static class ChatAttachmentUrls
{
    public static async Task<List<MessageDto>> ResolveAsync(
        IReadOnlyList<MessageDto> messages,
        IMediator mediator,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(mediator);
        cancellationToken.ThrowIfCancellationRequested();

        var resolved = new Dictionary<Guid, string>();
        var assets = messages.SelectMany(message => message.Attachments)
            .Select(file => file.FileAssetId.GetValueOrDefault())
            .Where(id => id != Guid.Empty)
            .Distinct();

        // The mediator can share a scoped DbContext. Resolve each asset once, sequentially.
        foreach (var id in assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var query = new GetFileDownloadUrlQuery(id, Inline: true);
                var download = await mediator.Send(query, cancellationToken).ConfigureAwait(false);
                resolved.Add(id, download.Url.OriginalString);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // One unavailable file leaves its stored reference intact. Never expose the error or signed URL in logs.
                continue;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (resolved.Count == 0)
        {
            return messages.ToList();
        }

        return messages.Select(message => message with
        {
            Attachments = message.Attachments.Select(file =>
                file.FileAssetId is Guid id && resolved.TryGetValue(id, out var url)
                    ? file with { Url = url }
                    : file).ToArray()
        }).ToList();
    }
}
