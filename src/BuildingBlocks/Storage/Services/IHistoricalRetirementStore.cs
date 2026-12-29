using System.Security.Cryptography;
using System.Text.Json;

namespace GhaylStack.Framework.Storage.Services;

/// <summary>
/// A separate capability for the Files relocation transaction and its committed retry.
/// No public storage method accepts a historical retirement or writes its proof.
/// </summary>
internal interface IHistoricalRetirementStore
{
    Task<string?> GenerationAsync(string key, long sizeBytes, CancellationToken cancellationToken);

    Task<string?> SuccessorGenerationAsync(string key, long sizeBytes, CancellationToken cancellationToken);

    Task<bool> TrySaveProofAsync(string key, ReadOnlyMemory<byte> proof, CancellationToken cancellationToken);

    Task DiscardProofAsync(string key, CancellationToken cancellationToken);

    Task<bool> TryRetireHistoricalAsync(string key, string generation, long sizeBytes,
        ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken);
}

internal static class HistoricalObject
{
    internal const int ProofLimit = 512;
    internal const string ProofMedia = "application/json";

    internal static void RequireKey(string key, string tenant, bool successor = false)
    {
        if (successor)
        {
            if (!ManagedUploadKeys.IsFinal(key, tenant))
            {
                throw new UnauthorizedAccessException("An exact canonical tenant successor is required.");
            }

            return;
        }

        if (key is null || !key.StartsWith("tenants/", StringComparison.Ordinal) ||
            !ManagedUploadKeys.IsFinal("public/" + key, tenant))
        {
            throw new UnauthorizedAccessException("An exact historical tenant asset key is required.");
        }
    }

    internal static void RequireGeneration(string generation)
    {
        if (generation is not { Length: 64 } ||
            !generation.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'))
        {
            throw new UnauthorizedAccessException("A recorded provider generation is required.");
        }
    }

    internal static string Generation(string location, long length, long modified, string? validator,
        string? version, long? created = null) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { location, length, modified, validator, version, created })));

    internal static MemoryStream OpenProof(ReadOnlyMemory<byte> proof)
    {
        if (proof.Length is <= 0 or > ProofLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(proof));
        }

        return new MemoryStream(proof.ToArray(), writable: false);
    }
}
