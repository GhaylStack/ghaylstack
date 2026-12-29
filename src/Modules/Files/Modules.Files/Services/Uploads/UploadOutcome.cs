using System.Runtime.ExceptionServices;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Files.Services.Uploads;

internal sealed class UploadOutcome(Guid id, string tenant, string actor)
{
    internal Guid Id { get; } = id;
    internal string Tenant { get; } = tenant;
    internal string Actor { get; } = actor;
    internal Guid EventId { get; } = Guid.NewGuid();
    internal UploadPath? Path { get; set; }
    internal UploadPublication? Publication { get; set; }
    internal string? OwnedCandidate { get; set; }
    internal DateTime? UpdatedAtUtc { get; set; }
    internal FileAssetDto? Result { get; set; }
    internal CustomException? Rejection { get; set; }
    internal ExceptionDispatchInfo? Failure { get; set; }
    internal bool DebitStarted { get; set; }
    internal bool Debited { get; set; }
    internal bool CommitStarted { get; set; }
    internal bool Committed { get; set; }
    internal bool RolledBack { get; set; }
}
