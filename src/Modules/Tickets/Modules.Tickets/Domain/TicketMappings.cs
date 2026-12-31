using System;
using System.Collections.Generic;
using System.Linq;
using GhaylStack.Modules.Tickets.Contracts.Dtos;

namespace GhaylStack.Modules.Tickets.Domain;

internal static class TicketMappings
{
    public static TicketDto ToDto(this Ticket t, int commentCount, DateTime now) =>
        new(
            Id: t.Id,
            Number: t.Number,
            Title: t.Title,
            Description: t.Description,
            Status: t.Status,
            Priority: t.Priority,
            ReporterUserId: t.ReporterUserId,
            AssignedToUserId: t.AssignedToUserId,
            ResolutionNote: t.ResolutionNote,
            CreatedAtUtc: t.CreatedAtUtc,
            UpdatedAtUtc: t.UpdatedAtUtc,
            ResolvedAtUtc: t.ResolvedAtUtc,
            ClosedAtUtc: t.ClosedAtUtc,
            CommentCount: commentCount,
            DeletedOnUtc: t.DeletedOnUtc,
            DeletedBy: t.DeletedBy,
            Category: t.Category,
            Sla: ReadPinnedSla(t, now));

    public static TicketCommentDto ToDto(this TicketComment c) =>
        new(
            Id: c.Id,
            TicketId: c.TicketId,
            AuthorUserId: c.AuthorUserId,
            Body: c.Body,
            CreatedAtUtc: c.CreatedAtUtc);

    private static TicketSlaDto? ReadPinnedSla(Ticket ticket, DateTime now)
    {
        if (ticket.SlaPolicyId is not Guid policyId)
        {
            return null;
        }

        if (ticket.SlaVersion is not int version || ticket.SlaUnitId is not Guid unitId)
        {
            throw new InvalidOperationException("A ticket with an SLA policy requires both a version and a unit.");
        }

        return new TicketSlaDto(
            PolicyId: policyId,
            Version: version,
            UnitId: unitId,
            Targets: SnapshotTargets(ticket.SlaTargets, now));
    }

    private static SlaTargetDto[] SnapshotTargets(IReadOnlyCollection<SlaTarget> targets, DateTime now)
    {
        var snapshot = new SlaTargetDto[targets.Count];

        // OrderBy keeps the loaded order for kinds that compare equal in this culture.
        IEnumerable<SlaTarget> ordered = snapshot.Length < 2
            ? targets
            : targets.OrderBy(static target => target.Kind, StringComparer.CurrentCulture);

        var index = 0;
        foreach (var target in ordered)
        {
            snapshot[index++] = target.ToDto(now);
        }

        return snapshot;
    }
}
