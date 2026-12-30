using FluentValidation;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.RevokeAllSessions;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeAllSessions;

/// <summary>
/// The request allows any exception ID or none. Dispatch must verify the
/// caller's identity and ownership of the session to keep.
/// </summary>
public sealed class RevokeAllSessionsCommandValidator : AbstractValidator<RevokeAllSessionsCommand>;
