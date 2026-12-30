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

    private Ticket()
    {
        Comments = _comments.AsReadOnly();
        SlaTargets = _slaTargets.AsReadOnly();
    }

    public string Number { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public TicketStatus Status { get; private set; }
    public TicketPriority Priority { get; private set; }
    public Guid ReporterUserId { get; private set; }
    public Guid? AssignedToUserId { get; private set; }
    public string? ResolutionNote { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public DateTime? ClosedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }
    public IReadOnlyCollection<TicketComment> Comments { get; }

    public string? Category { get; private set; }
    public Guid? SlaPolicyId { get; private set; }
    public Guid? SlaUnitId { get; private set; }
    public int? SlaVersion { get; private set; }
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
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var ticket = new Ticket
        {
            Id = Guid.CreateVersion7(),
            Number = number,
            Title = title.Trim(),
            Description = description?.Trim(),
            Priority = priority,
            ReporterUserId = reporterUserId,
            AssignedToUserId = assignedToUserId,
            Status = ActiveStatus(assignedToUserId),
            CreatedAtUtc = createdAtUtc ?? DateTime.UtcNow
        };
        ticket.AddDomainEvent(new TicketCreatedDomainEvent(
            ticket.Id, ticket.Number, ticket.Title, priority, reporterUserId, assignedToUserId,
            Guid.CreateVersion7(), UtcInstant(ticket.CreatedAtUtc)));
        return ticket;
    }

    internal void SetServiceLevel(string category, SlaPolicy? policy)
    {
        // A policy-free decision also belongs to the original ticket.
        if (Category is not null || SlaPolicyId.HasValue)
        {
            return;
        }

        if (policy is not null)
        {
            var response = NewTarget(SlaTarget.Response, policy.FirstResponseMinutes, policy.TenantId);
            var resolution = NewTarget(SlaTarget.Resolution, policy.ResolutionMinutes, policy.TenantId);

            SlaPolicyId = policy.Id;
            SlaUnitId = policy.UnitId;
            SlaVersion = policy.Version;
            _slaTargets.Add(response);
            _slaTargets.Add(resolution);
        }

        Category = category;
    }

    private SlaTarget NewTarget(string kind, int minutes, string tenantId)
    {
        var deadline = CreatedAtUtc.AddMinutes(minutes);
        return new SlaTarget
        {
            TicketId = Id,
            TenantId = tenantId,
            Kind = kind,
            DueAtUtc = deadline,
            NextCheckAtUtc = deadline
        };
    }

    public void Assign(Guid? assigneeUserId)
    {
        if (Status is TicketStatus.Closed or TicketStatus.Resolved)
        {
            throw Conflict("Tickets.CannotAssignInStatus").Localized<TicketsResources>("Tickets.CannotAssignInStatus", Status);
        }

        if (assigneeUserId == AssignedToUserId)
        {
            return;
        }

        var previous = AssignedToUserId;
        var now = DateTime.UtcNow;
        AssignedToUserId = assigneeUserId;
        ChangeStatus(ActiveStatus(assigneeUserId), now);
        AddDomainEvent(new TicketAssignedDomainEvent(
            Id, previous, assigneeUserId, Guid.CreateVersion7(), UtcInstant(now)));
    }

    public void Resolve(string? resolutionNote, DateTime? resolvedAtUtc = null)
    {
        if (Status == TicketStatus.Closed)
        {
            throw Conflict("Tickets.ClosedCannotResolve").Localized<TicketsResources>("Tickets.ClosedCannotResolve");
        }

        if (Status == TicketStatus.Resolved)
        {
            return;
        }

        var now = resolvedAtUtc ?? DateTime.UtcNow;
        ResolutionNote = TrimOptional(resolutionNote);
        ResolvedAtUtc = now;
        ChangeStatus(TicketStatus.Resolved, now);
    }

    public void Close()
    {
        if (Status == TicketStatus.Closed)
        {
            return;
        }

        if (Status != TicketStatus.Resolved)
        {
            throw Conflict("Tickets.OnlyResolvedCanClose").Localized<TicketsResources>("Tickets.OnlyResolvedCanClose", Status);
        }

        var now = DateTime.UtcNow;
        ClosedAtUtc = now;
        ChangeStatus(TicketStatus.Closed, now);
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
        ChangeStatus(ActiveStatus(AssignedToUserId), DateTime.UtcNow);
    }

    public void UpdateDetails(string title, string? description, TicketPriority priority)
    {
        if (Status == TicketStatus.Closed)
        {
            throw Conflict("Tickets.ClosedCannotEdit").Localized<TicketsResources>("Tickets.ClosedCannotEdit");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        Title = title.Trim();
        Description = TrimOptional(description);
        Priority = priority;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public Guid AddComment(Guid authorUserId, string body) =>
        AddComment(authorUserId, body, DateTime.UtcNow);

    internal Guid AddComment(Guid authorUserId, string body, DateTime atUtc)
    {
        if (Status == TicketStatus.Closed)
        {
            throw Conflict("Tickets.ClosedCannotComment").Localized<TicketsResources>("Tickets.ClosedCannotComment");
        }

        var comment = TicketComment.Create(Id, authorUserId, body, atUtc);
        _comments.Add(comment);
        UpdatedAtUtc = atUtc;
        AddDomainEvent(new TicketCommentAddedDomainEvent(
            Id, comment.Id, authorUserId, Guid.CreateVersion7(), UtcInstant(atUtc)));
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

    private void ChangeStatus(TicketStatus next, DateTime atUtc)
    {
        UpdatedAtUtc = atUtc;
        if (Status == next)
        {
            return;
        }

        var previous = Status;
        Status = next;
        AddDomainEvent(new TicketStatusChangedDomainEvent(
            Id, previous, next, Guid.CreateVersion7(), UtcInstant(atUtc)));
    }

    private static TicketStatus ActiveStatus(Guid? assignee) =>
        assignee.HasValue ? TicketStatus.InProgress : TicketStatus.Open;

    private static string? TrimOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static DateTimeOffset UtcInstant(DateTime utc) =>
        new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    private static CustomException Conflict(string message) =>
        new(message, errors: [], statusCode: HttpStatusCode.Conflict);
}
