using GhaylStack.Modules.Auditing.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Auditing.Contracts.v1.GetAuditById;

public sealed record GetAuditByIdQuery(Guid Id) : IQuery<AuditDetailDto>;