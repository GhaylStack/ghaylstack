#pragma warning disable CA1716 // The public Shared namespace is part of the cross-module contract.
namespace GhaylStack.Framework.Shared.Auditing;
#pragma warning restore CA1716

/// <summary>Exclude this member from audit snapshots, including both sides of a change.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class AuditIgnoreAttribute : Attribute;

/// <summary>
/// Signals a protected value. A consumer that cannot honor the requested treatment
/// must keep the original value out of the audit stream.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class AuditSensitiveAttribute(bool hash = false, bool redact = false) : Attribute
{
#pragma warning disable CA1019 // Existing consumers use both positional and named init-only attribute arguments.
    public bool Hash { get; init; } = hash;

    public bool Redact { get; init; } = redact;
#pragma warning restore CA1019
}
