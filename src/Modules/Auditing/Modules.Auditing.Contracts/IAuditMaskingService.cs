using System.Globalization;

namespace GhaylStack.Modules.Auditing.Contracts;

/// <summary>A protected payload and the number of replacements made during this pass.</summary>
public readonly record struct MaskingResult(object Payload, int MaskedFieldCount)
{
    /// <summary>This indicator reports replacements only. It cannot authorize storage.</summary>
    public bool Masked => MaskedFieldCount > 0;

    // Formatting the result for diagnostics must never format the payload.
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"Masked fields = {MaskedFieldCount}");
}

public interface IAuditMaskingService
{
    MaskingResult ApplyMasking(object payload);
}
