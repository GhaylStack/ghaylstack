using System.Buffers;
using System.Security.Cryptography;

namespace GhaylStack.Framework.Storage.Services;

/// <summary>
/// Unmetered removal of a protected canonical object authorized by the asset owner.
/// The caller holds the asset lock and must first verify ownership, historical grant
/// retirement, and absence of live and restorable references.
/// </summary>
public interface IUploadRetirementStore
{
    /// <summary>
    /// Return true for confirmed absence or verified removal, false for a changed object.
    /// Failures with an uncertain outcome require reconciliation. SHA-256 is the 32-byte digest.
    /// </summary>
    Task<bool> TryRetireAsync(string key, long sizeBytes, ReadOnlyMemory<byte> sha256,
        CancellationToken cancellationToken);
}

internal static class RetirementContent
{
    internal static byte[] Validate(string key, string tenant, long sizeBytes, ReadOnlyMemory<byte> sha256)
    {
        if (!ManagedUploadKeys.IsFinal(key, tenant))
        {
            throw new UnauthorizedAccessException("Only canonical tenant assets can be retired.");
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        if (sha256.Length != SHA256.HashSizeInBytes)
        {
            throw new ArgumentException("An exact SHA-256 digest is required.", nameof(sha256));
        }

        // A caller-owned memory region may change while the provider is awaiting I/O.
        return sha256.ToArray();
    }

    internal static async Task<bool> MatchesAsync(Stream body, long size, byte[] expected, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            while (size > 0)
            {
                token.ThrowIfCancellationRequested();
                var take = (int)Math.Min(size, buffer.Length);
                var count = await body.ReadAsync(buffer.AsMemory(0, take), token).ConfigureAwait(false);
                if (count is <= 0 || count > take)
                {
                    throw new EndOfStreamException("The provider returned an incomplete object.");
                }

                hash.AppendData(buffer, 0, count);
                size -= count;
            }

            if (await body.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException("The provider returned more than the measured object length.");
            }

            return CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), expected);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
