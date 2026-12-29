using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services.Scanning;

internal static class ClamAvProtocol
{
    private const int ChunkSize = 64 * 1024;
    private const int MaxReplyBytes = 1024;
    private static readonly byte[] Command = "zINSTREAM\0"u8.ToArray();
    private static readonly byte[] EndChunk = new byte[sizeof(uint)];

    // A new non-session connection per object prevents a verdict belonging to another request.
    public static async Task<(ScanStatus Status, byte[] Digest)> ScanAsync(
        ClamAvConnectionSettings endpoint, Stream source, long length, CancellationToken token)
    {
        if (length < 1 || length > endpoint.MaxBytes) throw new InvalidDataException();

        var target = await endpoint.ResolveAsync(token);
        using var client = new TcpClient(target.AddressFamily) { NoDelay = true };
        await client.ConnectAsync(target, token);
        using var wire = client.GetStream();
        await wire.WriteAsync(Command, token);
        var digest = await HashExactAsync(source, length, wire, token);

        // A reply/close before the terminating frame cannot be a complete scan.
        if (client.Client.Poll(0, SelectMode.SelectRead)) return (ScanStatus.ScanFailed, digest);
        await wire.WriteAsync(EndChunk, token);
        return (await ReceiveAsync(wire, token), digest);
    }

    // Read exactly the HEAD length even with short, non-seekable stream reads. A single
    // trailing byte disproves the length and must prevent the end-of-stream frame.
    private static async Task<byte[]> HashExactAsync(
        Stream source, long length, NetworkStream wire, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[ChunkSize + sizeof(uint)];
        try
        {
            for (var remaining = length; remaining > 0;)
            {
                token.ThrowIfCancellationRequested();
                var count = (int)Math.Min(remaining, ChunkSize);
                var data = buffer.AsMemory(sizeof(uint), count);
                await source.ReadExactlyAsync(data, token);
                hash.AppendData(data.Span);
                BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)count);
                await wire.WriteAsync(buffer.AsMemory(0, count + sizeof(uint)), token);

                remaining -= count;
            }

            if (await source.ReadAsync(buffer.AsMemory(0, 1), token) != 0) throw new InvalidDataException();
            return hash.GetHashAndReset();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    private static async Task<ScanStatus> ReceiveAsync(NetworkStream wire, CancellationToken token)
    {
        // INSTREAM is a single command outside IDSESSION. Require one complete NUL record
        // and EOF, including when a second record is delayed until a later TCP read.
        var reply = new byte[MaxReplyBytes + 1];
        try
        {
            var used = 0;
            while (used <= MaxReplyBytes)
            {
                var count = await wire.ReadAsync(reply.AsMemory(used), token);
                if (count == 0) return Parse(reply.AsSpan(0, used));
                used += count;
            }

            return ScanStatus.ScanFailed;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(reply);
        }
    }

    private static ScanStatus Parse(ReadOnlySpan<byte> reply)
    {
        if (reply.SequenceEqual("stream: OK\0"u8)) return ScanStatus.Clean;

        ReadOnlySpan<byte> prefix = "stream: "u8;
        ReadOnlySpan<byte> suffix = " FOUND\0"u8;
        if (reply.Length <= prefix.Length + suffix.Length ||
            !reply.StartsWith(prefix) || !reply.EndsWith(suffix))
        {
            return ScanStatus.ScanFailed;
        }

        var signature = reply[prefix.Length..^suffix.Length];
        if (!char.IsAsciiLetterOrDigit((char)signature[0]) ||
            signature.SequenceEqual("OK"u8) || signature.SequenceEqual("ERROR"u8) ||
            signature.SequenceEqual("FOUND"u8) ||
            signature.StartsWith("Heuristics.Limits.Exceeded"u8))
        {
            return ScanStatus.ScanFailed;
        }

        foreach (var symbol in signature)
        {
            if (symbol is < 0x21 or > 0x7e or (byte)':') return ScanStatus.ScanFailed;
        }

        return ScanStatus.Infected;
    }
}
