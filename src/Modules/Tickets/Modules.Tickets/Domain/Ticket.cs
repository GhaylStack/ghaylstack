using System;
using System.Collections.Generic;
using System.Net;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Domain.Events;
using GhaylStack.Modules.Tickets.Localization;

namespace GhaylStack.Modules.Tickets.Domain;

public sealed class Ticket : AggregateRoot<Guid>, ISoftDeletable
{
    private readonly List<TicketComment> _comments = [];
    private readonly List<SlaTarget> _slaTargets = [];

    public string Number { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public TicketStatus Status { get; private set; }
    public TicketPriority Priority { get; private set; }
    public Guid ReporterUserId { get; private set; }
    public Guid? AssignedToUserId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public string? ResolutionNote { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }
    public string? Category { get; private set; }
    public Guid? SlaPolicyId { get; private set; }
    public Guid? SlaUnitId { get; private set; }
    public int? SlaVersion { get; private set; }
    public IReadOnlyCollection<TicketComment> Comments { get; }
    public IReadOnlyCollection<SlaTarget> SlaTargets { get; }

    public static Ticket Create(
        string number,
        string title,
        string? description,
        TicketPriority priority,
        Guid reporterUserId,
        Guid? assignedToUserId,
        DateTime? createdAtUtc = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        return new Ticket(
            number, RequiredTitle(title), description?.Trim(), priority,
            reporterUserId, assignedToUserId, createdAtUtc ?? DateTime.UtcNow);
    }

    private Ticket()
    {
        Comments = _comments.AsReadOnly();
        SlaTargets = _slaTargets.AsReadOnly();
    }

    // Only opening a ticket records a creation event. EF uses the parameterless path.
    private Ticket(
        string number,
        string title,
        string? description,
        TicketPriority priority,
        Guid reporterUserId,
        Guid? assignedToUserId,
        DateTime openedAt) : this()
    {
        Id = Guid.CreateVersion7();
        CreatedAtUtc = openedAt;
        ReporterUserId = reporterUserId;
        AssignedToUserId = assignedToUserId;
        Status = ActiveStatus(assignedToUserId);
        Number = number;
        Title = title;
        Description = description;
        Priority = priority;

        AddDomainEvent(new TicketCreatedDomainEvent(
            Id, Number, Title, Priority, ReporterUserId, AssignedToUserId,
            Guid.CreateVersion7(), EventTime(openedAt)));
    }

    public void Assign(Guid? assigneeUserId)
    {
        if (Status is TicketStatus.Resolved or TicketStatus.Closed)
        {
            throw new CustomException("Tickets.CannotAssignInStatus", Array.Empty<string>(), HttpStatusCode.Conflict)
                .Localized<TicketsResources>("Tickets.CannotAssignInStatus", Status);
        }

        var previous = AssignedToUserId;
        if (previous == assigneeUserId)
        {
            return;
        }

        var at = DateTime.UtcNow;
        AssignedToUserId = assigneeUserId;
        UpdateStatus(ActiveStatus(assigneeUserId), at);
        AddDomainEvent(new TicketAssignedDomainEvent(
            Id, previous, assigneeUserId, Guid.CreateVersion7(), EventTime(at)));
    }

    public void Resolve(string? resolutionNote, DateTime? resolvedAtUtc = null)
    {
        switch (Status)
        {
            case TicketStatus.Resolved:
                return;
            case TicketStatus.Closed:
                throw new CustomException("Tickets.ClosedCannotResolve", Array.Empty<string>(), HttpStatusCode.Conflict)
                    .Localized<TicketsResources>("Tickets.ClosedCannotResolve");
            default:
                var at = resolvedAtUtc ?? DateTime.UtcNow;
                ResolutionNote = OptionalText(resolutionNote);
                ResolvedAtUtc = at;
                UpdateStatus(TicketStatus.Resolved, at);
                break;
        }
    }

    public void Close()
    {
        switch (Status)
        {
            case TicketStatus.Resolved:
                var at = DateTime.UtcNow;
                ClosedAtUtc = at;
                UpdateStatus(TicketStatus.Closed, at);
                break;
            case TicketStatus.Closed:
                return;
            default:
                throw new CustomException("Tickets.OnlyResolvedCanClose", Array.Empty<string>(), HttpStatusCode.Conflict)
                    .Localized<TicketsResources>("Tickets.OnlyResolvedCanClose", Status);
        }
    }

    public void Reopen()
    {
        if (Status is TicketStatus.Open or TicketStatus.InProgress)
        {
            return;
        }

        ResolutionNote = null;
        ResolvedAtUtc = null;
        ClosedAtUtc = null;
        UpdateStatus(ActiveStatus(AssignedToUserId), DateTime.UtcNow);
    }

    public void UpdateDetails(string title, string? description, TicketPriority priority)
    {
        if (Status == TicketStatus.Closed)
        {
            throw new CustomException("Tickets.ClosedCannotEdit", Array.Empty<string>(), HttpStatusCode.Conflict)
                .Localized<TicketsResources>("Tickets.ClosedCannotEdit");
        }

        Title = RequiredTitle(title);
        Description = OptionalText(description);
        Priority = priority;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public Guid AddComment(Guid authorUserId, string body) =>
        RecordComment(authorUserId, body, null);

    internal Guid AddComment(Guid authorUserId, string body, DateTime atUtc) =>
        RecordComment(authorUserId, body, atUtc);

    private Guid RecordComment(Guid authorUserId, string body, DateTime? suppliedTime)
    {
        var atUtc = Status switch
        {
            TicketStatus.Closed => throw new CustomException(
                "Tickets.ClosedCannotComment", Array.Empty<string>(), HttpStatusCode.Conflict)
                .Localized<TicketsResources>("Tickets.ClosedCannotComment"),
            _ => suppliedTime ?? DateTime.UtcNow
        };

        var comment = TicketComment.Create(Id, authorUserId, body, atUtc);
        _comments.Add(comment);
        UpdatedAtUtc = atUtc;
        AddDomainEvent(new TicketCommentAddedDomainEvent(
            Id, comment.Id, authorUserId, Guid.CreateVersion7(), EventTime(atUtc)));
        return comment.Id;
    }

    public void Restore()
    {
        if (!IsDeleted)
        {
            return;
        }

        IsDeleted = false;
        DeletedOnUtc = null;
        DeletedBy = null;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    internal void SetServiceLevel(string category, SlaPolicy? policy)
    {
        if (Category is not null || SlaPolicyId.HasValue)
        {
            return;
        }

        if (policy is not null)
        {
            // Both deadlines must be representable before changing any ticket state.
            var response = MakeTarget(policy.TenantId, SlaTarget.Response, policy.FirstResponseMinutes);
            var resolution = MakeTarget(policy.TenantId, SlaTarget.Resolution, policy.ResolutionMinutes);

            _slaTargets.Add(response);
            _slaTargets.Add(resolution);
            SlaPolicyId = policy.Id;
            SlaUnitId = policy.UnitId;
            SlaVersion = policy.Version;
        }

        Category = category;
    }

    private SlaTarget MakeTarget(string tenantId, string kind, int minutes)
    {
        var due = CreatedAtUtc.AddMinutes(minutes);
        return new SlaTarget
        {
            TenantId = tenantId,
            TicketId = Id,
            Kind = kind,
            DueAtUtc = due,
            NextCheckAtUtc = due
        };
    }

    private void UpdateStatus(TicketStatus next, DateTime at)
    {
        // Owner transfers update the timestamp even when the active status stays the same.
        UpdatedAtUtc = at;
        var previous = Status;
        if (previous != next)
        {
            Status = next;
            AddDomainEvent(new TicketStatusChangedDomainEvent(
                Id, previous, next, Guid.CreateVersion7(), EventTime(at)));
        }
    }

    private static TicketStatus ActiveStatus(Guid? owner) =>
        owner.HasValue ? TicketStatus.InProgress : TicketStatus.Open;

    private static string RequiredTitle(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        return title.Trim();
    }

    private static string? OptionalText(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static DateTimeOffset EventTime(DateTime at) => new(at.Ticks, TimeSpan.Zero);
}
