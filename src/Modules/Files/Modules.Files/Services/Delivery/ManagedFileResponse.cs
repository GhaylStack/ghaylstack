using System.Buffers;
using System.Globalization;
using GhaylStack.Framework.Storage.DTOs;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal static class ManagedFileResponse
{
    private const int BlockSize = 64 * 1024;

    internal static void Protect(HttpContext context)
    {
        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
        {
            statusPages.Enabled = false;
        }

        var response = context.Response;
        response.OnStarting(static state =>
        {
            SetNoStore((HttpResponse)state);
            return Task.CompletedTask;
        }, response);
        SetNoStore(response);
        ClearObjectHeaders(response);
    }

    private static void SetNoStore(HttpResponse response)
    {
        var headers = response.Headers;
        headers.CacheControl = "private, no-store, no-cache, max-age=0, must-revalidate";
        headers.Pragma = "no-cache";
        headers.Expires = "0";
        headers["Surrogate-Control"] = "no-store";
        headers["Referrer-Policy"] = "no-referrer";
        headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        headers.XContentTypeOptions = "nosniff";
        headers.Remove(HeaderNames.ETag);
        headers.Remove(HeaderNames.LastModified);
        headers.Remove(HeaderNames.Location);
        headers.Remove(HeaderNames.ContentLocation);
        headers.Remove(HeaderNames.Age);
        headers.Remove("Content-MD5");
        headers.Remove("Digest");
        headers.Remove("Content-Digest");
        headers.Remove("Repr-Digest");
        headers.Remove("Link");
        headers.Remove("X-Accel-Redirect");
        headers.Remove("X-Sendfile");
    }

    private static void ClearObjectHeaders(HttpResponse response)
    {
        response.Headers.Remove(HeaderNames.ContentDisposition);
        response.Headers.Remove(HeaderNames.ContentEncoding);
        response.Headers.Remove(HeaderNames.ContentRange);
        response.Headers.Remove(HeaderNames.AcceptRanges);
        response.ContentType = null;
        response.ContentLength = null;
    }

    internal static void Reject(HttpResponse response, int status = StatusCodes.Status404NotFound)
    {
        ClearObjectHeaders(response);
        response.StatusCode = status;
        response.ContentLength = 0;
    }

    internal static async Task SendAsync(HttpContext context, ManagedFileDownload download,
        CancellationToken cancellationToken)
    {
        var response = context.Response;
        var request = context.Request;
        var file = download.Response;
        var size = file.ContentLength!.Value;
        var range = SelectRange(request, size);
        if (range is null)
        {
            Reject(response, StatusCodes.Status416RangeNotSatisfiable);
            response.Headers.ContentRange = string.Create(CultureInfo.InvariantCulture, $"bytes */{size}");
            return;
        }

        var (start, count, partial) = range.Value;
        response.StatusCode = partial ? StatusCodes.Status206PartialContent : StatusCodes.Status200OK;
        if (partial)
        {
            response.Headers.ContentRange = string.Create(CultureInfo.InvariantCulture,
                $"bytes {start}-{start + count - 1}/{size}");
        }

        response.Headers.AcceptRanges = "bytes";
        response.Headers.ContentDisposition = Disposition(download);
        response.ContentType = file.ContentType;
        response.ContentLength = count;
        if (HttpMethods.IsHead(request.Method) || count == 0)
        {
            return;
        }

        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        await SendBytesAsync(file.Stream, response.Body, start, count, cancellationToken).ConfigureAwait(false);
    }

    private static string Disposition(ManagedFileDownload download)
    {
        var file = download.Response;
        var image = file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
        var preview = download.Inline && (image || (download.OriginalName is not null &&
            file.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase)));
        if (download.OriginalName is null)
        {
            return preview ? "inline" : $"attachment; filename=\"{file.FileName}\"";
        }

        var name = download.OriginalName;
        if (name.Length is 0 or > 255 || name.Any(c => char.IsControl(c) || c is '/' or '\\' or ':' ||
            char.GetUnicodeCategory(c) == UnicodeCategory.Format) ||
            !Path.GetExtension(name).Equals(Path.GetExtension(file.FileName), StringComparison.OrdinalIgnoreCase))
        {
            name = file.FileName;
        }

        var disposition = new ContentDispositionHeaderValue(preview ? "inline" : "attachment");
        disposition.SetHttpFileName(name);
        return disposition.ToString();
    }

    private static (long Offset, long Length, bool Partial)? SelectRange(HttpRequest request, long size)
    {
        var headers = request.Headers;
        // No persistent validators are issued. If-Range cannot match, so send the fresh representation.
        if (headers.Range.Count == 0 || headers.IfRange.Count != 0)
        {
            return (0, size, false);
        }

        if (size == 0 || headers.Range.Count != 1 || headers.Range[0] is not { Length: > 0 and <= 128 } value ||
            !RangeHeaderValue.TryParse(value, out var range) ||
            !range.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase) || range.Ranges.Count != 1)
        {
            return null;
        }

        var item = range.Ranges.Single();
        if (item.From is { } start)
        {
            var end = Math.Min(size - 1, item.To ?? size - 1);
            return start <= end ? (start, end - start + 1, true) : null;
        }

        var suffix = Math.Min(item.To ?? 0, size);
        return suffix > 0 ? (size - suffix, suffix, true) : null;
    }

    private static async Task SendBytesAsync(Stream input, Stream output, long offset, long count,
        CancellationToken cancellationToken)
    {
        if (input.CanSeek)
        {
            input.Seek(offset, SeekOrigin.Begin);
            offset = 0;
        }

        var buffer = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            // A non-seekable SDK body requires consuming the prefix. Never buffer the file or
            // read beyond the requested end, even if the provider returns an oversized stream.
            while (offset > 0 || count > 0)
            {
                var remaining = offset > 0 ? offset : count;
                var length = (int)Math.Min(BlockSize, remaining);
                var read = await input.ReadAsync(buffer.AsMemory(0, length), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("The admitted object ended early.");
                }

                if (offset > 0)
                {
                    offset -= read;
                    continue;
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                count -= read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
