using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Domain.Events;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.CreateTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.DeleteTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTicketComments;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.SearchTickets;
using GhaylStack.Modules.Tickets.Localization;

namespace GhaylStack.Tests.Tickets.Acceptance;

public sealed class TicketInputContractTests
{
    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void Submission_preserves_the_number_and_the_event_records_the_original_decision(DateTimeKind kind)
    {
        var submitted = new DateTime(2026, 6, 3, 11, 55, 41, kind).AddTicks(87);
        var reporter = Guid.NewGuid();
        const string label = "  Queue-07  ";
        var ticket = Ticket.Create(number: label, title: "  Access \t request \n", description: " \t ",
            priority: TicketPriority.High, reporterUserId: reporter, assignedToUserId: Guid.Empty, createdAtUtc: submitted);

        Assert.Equal(label, ticket.Number);
        Assert.Equal("Access \t request", ticket.Title);
        Assert.Equal(string.Empty, ticket.Description);
        Assert.Equal(TicketStatus.InProgress, ticket.Status);
        Assert.Equal(submitted.Ticks, ticket.CreatedAtUtc.Ticks);
        Assert.Equal(kind, ticket.CreatedAtUtc.Kind);
        Assert.Null(ticket.UpdatedAtUtc);
        Assert.Equal(7, ticket.Id.Version);
        var notice = Assert.IsType<TicketCreatedDomainEvent>(Assert.Single(ticket.DomainEvents));

        ticket.UpdateDetails(title: "  Edited ", description: "\r\n", priority: TicketPriority.Low);

        Assert.Equal("Edited", ticket.Title);
        Assert.Null(ticket.Description);
        Assert.NotNull(ticket.UpdatedAtUtc);
        Assert.Same(notice, Assert.Single(ticket.DomainEvents));
        Assert.Equal(7, notice.EventId.Version);
        Assert.NotEqual(ticket.Id, notice.EventId);
        Assert.Equal(ticket.Id, notice.TicketId);
        Assert.Equal(label, notice.Number);
        Assert.Equal("Access \t request", notice.Title);
        Assert.Equal(reporter, notice.ReporterUserId);
        Assert.Equal(Guid.Empty, notice.AssignedToUserId);
        Assert.Equal(TicketPriority.High, notice.Priority);
        Assert.Equal(submitted.Ticks, notice.OccurredOnUtc.Ticks);
        Assert.Equal(TimeSpan.Zero, notice.OccurredOnUtc.Offset);
    }

    [Fact]
    public void Invalid_text_reports_the_first_offending_field_without_changing_existing_work()
    {
        var reporter = Guid.NewGuid();
        Ticket Submit(string number, string title) => Ticket.Create(number, title, null, TicketPriority.Low, reporter, null);

        Assert.Throws<ArgumentNullException>("number", () => Submit(null!, null!));
        Assert.Throws<ArgumentException>("number", () => Submit("\u2003", ""));
        Assert.Throws<ArgumentNullException>("title", () => Submit("A", null!));
        Assert.Throws<ArgumentException>("title", () => Submit("A", "\t"));

        var ticket = Submit("A", "original");
        ticket.ClearDomainEvents();
        Assert.Throws<ArgumentException>("title", () => ticket.UpdateDetails("  ", "changed", TicketPriority.High));
        Assert.Throws<ArgumentException>("body", () => ticket.AddComment(reporter, " \n "));
        Assert.Equal("original", ticket.Title);
        Assert.Equal(TicketPriority.Low, ticket.Priority);
        Assert.Null(ticket.Description);
        Assert.Null(ticket.UpdatedAtUtc);
        Assert.Empty(ticket.Comments);
        Assert.Empty(ticket.DomainEvents);
    }

    [Fact]
    public void A_resolved_ticket_rejects_even_an_unchanged_assignee_but_keeps_follow_up_comments()
    {
        var owner = Guid.NewGuid();
        var resolved = new DateTime(2025, 7, 13, 12, 0, 0, DateTimeKind.Utc);
        var ticket = Ticket.Create("Q-4", "Access", null, TicketPriority.Low, Guid.NewGuid(), owner, resolved.AddHours(-1));
        ticket.Resolve(resolutionNote: "  ", resolvedAtUtc: resolved);
        ticket.ClearDomainEvents();

        var denied = Assert.Throws<CustomException>(() => ticket.Assign(assigneeUserId: owner));
        Assert.Equal("Tickets.CannotAssignInStatus", denied.MessageKey);
        Assert.Equal(typeof(TicketsResources), denied.ResourceSource);
        Assert.Equal(TicketStatus.Resolved, Assert.IsType<TicketStatus>(Assert.Single(denied.MessageArgs)));
        Assert.Equal(resolved, ticket.UpdatedAtUtc);
        Assert.Empty(ticket.DomainEvents);

        var id = ticket.AddComment(authorUserId: owner, body: "  Follow up  ");
        var child = Assert.Single(ticket.Comments);
        var posted = Assert.IsType<TicketCommentAddedDomainEvent>(Assert.Single(ticket.DomainEvents));
        Assert.Equal(7, id.Version);
        Assert.Equal(id, child.Id);
        Assert.Equal("Follow up", child.Body);
        Assert.Equal(ticket.Id, posted.TicketId);
        Assert.Equal(id, posted.CommentId);
        Assert.Equal(owner, posted.AuthorUserId);
        Assert.Equal(child.CreatedAtUtc, ticket.UpdatedAtUtc);
        Assert.Equal(child.CreatedAtUtc, posted.OccurredOnUtc.UtcDateTime);
        Assert.Equal(TicketStatus.Resolved, ticket.Status);
        Assert.Equal(resolved, ticket.ResolvedAtUtc);
        Assert.Null(ticket.ResolutionNote);
    }

    [Fact]
    public async Task Validation_counts_the_original_body_in_utf16_units_independently_of_the_ticket_id()
    {
        var validator = new AddTicketCommentCommandValidator();
        var token = TestContext.Current.CancellationToken;
        var full = new AddTicketCommentCommand(Guid.Empty, new string('z', 8190) + "\U0001F4AC");
        Assert.True((await validator.ValidateAsync(full, token)).IsValid);

        var over = await validator.ValidateAsync(full with { Body = " " + full.Body }, token);
        var length = Assert.Single(over.Errors);
        Assert.Equal(nameof(AddTicketCommentCommand.Body), length.PropertyName);
        Assert.Equal("MaximumLengthValidator", length.ErrorCode);

        var blank = await validator.ValidateAsync(full with { Body = new string(' ', 8193) }, token);
        Assert.Equal(new[] { "NotEmptyValidator", "MaximumLengthValidator" }, blank.Errors.Select(e => e.ErrorCode));
        var missing = await validator.ValidateAsync(full with { Body = null! }, token);
        Assert.Equal("NotEmptyValidator", Assert.Single(missing.Errors).ErrorCode);
    }

    [Fact]
    public async Task Missing_messages_precede_cancellation_and_canceled_reads_and_creation_need_no_services()
    {
        // Any premature access to a dependency fails before the expected guard.
        var create = new CreateTicketCommandHandler(dbContext: null!, currentUser: null!, sla: null!);
        var delete = new DeleteTicketCommandHandler(dbContext: null!, sla: null!);
        var list = new ListTicketCommentsQueryHandler(dbContext: null!, sla: null!);
        var search = new SearchTicketsQueryHandler(dbContext: null!, sla: null!);
        var token = new CancellationToken(canceled: true);
        static async Task ConsumeAsync<T>(ValueTask<T> result) => await result;

        var noCreate = ConsumeAsync(create.Handle(command: null!, cancellationToken: token));
        var noDelete = ConsumeAsync(delete.Handle(command: null!, cancellationToken: token));
        var noList = ConsumeAsync(list.Handle(query: null!, cancellationToken: token));
        var noSearch = ConsumeAsync(search.Handle(query: null!, cancellationToken: token));

        await Assert.ThrowsAsync<ArgumentNullException>("command", () => noCreate);
        await Assert.ThrowsAsync<ArgumentNullException>("command", () => noDelete);
        await Assert.ThrowsAsync<ArgumentNullException>("query", () => noList);
        await Assert.ThrowsAsync<ArgumentNullException>("query", () => noSearch);

        Task[] pending =
        [
            create.Handle(new CreateTicketCommand("Access"), token).AsTask(),
            list.Handle(new ListTicketCommentsQuery(Guid.NewGuid()), token).AsTask(),
            search.Handle(new SearchTicketsQuery(), token).AsTask()
        ];
        foreach (var task in pending)
        {
            var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            Assert.Equal(token, canceled.CancellationToken);
        }
    }
}
