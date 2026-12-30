using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Domain.Events;
using GhaylStack.Modules.Tickets.Localization;

namespace Tickets.Tests;

public sealed class TicketLifecycleContractTests
{
    private static readonly DateTime Created = new(2025, 3, 8, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(false, TicketStatus.Open)]
    [InlineData(true, TicketStatus.InProgress)]
    public void ClosingActiveWorkReportsItsStatusAndDoesNotMutateIt(bool assigned, TicketStatus expected)
    {
        Guid? owner = assigned ? Guid.NewGuid() : null;
        var ticket = Start(owner);
        var initial = Assert.Single(ticket.DomainEvents);

        var conflict = Assert.Throws<CustomException>(ticket.Close);

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("Tickets.OnlyResolvedCanClose", conflict.MessageKey);
        Assert.Equal(typeof(TicketsResources), conflict.ResourceSource);
        Assert.Equal(expected, Assert.IsType<TicketStatus>(Assert.Single(conflict.MessageArgs)));
        Assert.Equal(expected, ticket.Status);
        Assert.Equal(owner, ticket.AssignedToUserId);
        Assert.Null(ticket.UpdatedAtUtc);
        Assert.Null(ticket.ResolvedAtUtc);
        Assert.Null(ticket.ClosedAtUtc);
        Assert.Same(initial, Assert.Single(ticket.DomainEvents));
    }

    [Fact]
    public void AssignmentAndTransferPublishOnlyTheTransitionsThatOccurred()
    {
        var ticket = Start(null);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        ticket.ClearDomainEvents();
        ticket.Assign(first);
        ticket.Assign(first);
        ticket.Assign(second);
        ticket.Assign(null);
        ticket.Assign(null);

        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Null(ticket.AssignedToUserId);
        Assert.Collection(ticket.DomainEvents,
            e => AssertTransition(Assert.IsType<TicketStatusChangedDomainEvent>(e), TicketStatus.Open, TicketStatus.InProgress),
            e => AssertAssignment(Assert.IsType<TicketAssignedDomainEvent>(e), null, first),
            e => AssertAssignment(Assert.IsType<TicketAssignedDomainEvent>(e), first, second),
            e => AssertTransition(Assert.IsType<TicketStatusChangedDomainEvent>(e), TicketStatus.InProgress, TicketStatus.Open),
            e => AssertAssignment(Assert.IsType<TicketAssignedDomainEvent>(e), second, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolutionAndClosureAreRepeatableAndReopenRestoresTheCorrectQueue(bool assigned)
    {
        Guid? owner = assigned ? Guid.NewGuid() : null;
        var ticket = Start(owner);
        var resolved = Created.AddMinutes(15);
        ticket.ClearDomainEvents();
        ticket.Resolve("  complete  ", resolved);
        ticket.Resolve("replacement", resolved.AddHours(1));
        Assert.Equal("complete", ticket.ResolutionNote);
        Assert.Equal(resolved, ticket.ResolvedAtUtc);
        var resolution = Assert.IsType<TicketStatusChangedDomainEvent>(Assert.Single(ticket.DomainEvents));
        Assert.Equal(new DateTimeOffset(resolved), resolution.OccurredOnUtc);
        Assert.Equal(ticket.Id, resolution.TicketId);
        ticket.Close();
        var closed = ticket.ClosedAtUtc;
        Assert.NotNull(closed);
        ticket.Close();
        Assert.Equal(closed, ticket.ClosedAtUtc);
        ticket.ClearDomainEvents();
        Assert.Throws<CustomException>(() => ticket.Assign(Guid.NewGuid()));
        Assert.Throws<CustomException>(() => ticket.Resolve(null));
        Assert.Throws<CustomException>(() => ticket.UpdateDetails("changed", null, TicketPriority.Critical));
        Assert.Throws<CustomException>(() => ticket.AddComment(ticket.ReporterUserId, "comment"));
        Assert.Equal(closed, ticket.UpdatedAtUtc);
        Assert.Equal(owner, ticket.AssignedToUserId);
        Assert.Equal("Subject", ticket.Title);
        Assert.Equal(TicketPriority.Medium, ticket.Priority);
        Assert.Empty(ticket.Comments);
        Assert.Empty(ticket.DomainEvents);
        ticket.Reopen();
        ticket.Reopen();
        var active = assigned ? TicketStatus.InProgress : TicketStatus.Open;
        Assert.Equal(active, ticket.Status);
        Assert.Null(ticket.ResolutionNote);
        Assert.Null(ticket.ResolvedAtUtc);
        Assert.Null(ticket.ClosedAtUtc);
        AssertTransition(Assert.IsType<TicketStatusChangedDomainEvent>(Assert.Single(ticket.DomainEvents)), TicketStatus.Closed, active);
    }

    private static Ticket Start(Guid? owner) =>
        Ticket.Create("T-42", " Subject ", null, TicketPriority.Medium, Guid.NewGuid(), owner, Created);

    private static void AssertTransition(TicketStatusChangedDomainEvent change, TicketStatus before, TicketStatus after)
    {
        Assert.Equal(before, change.PreviousStatus);
        Assert.Equal(after, change.NewStatus);
    }

    private static void AssertAssignment(TicketAssignedDomainEvent assignment, Guid? before, Guid? after)
    {
        Assert.Equal(before, assignment.PreviousAssigneeUserId);
        Assert.Equal(after, assignment.NewAssigneeUserId);
    }
}
