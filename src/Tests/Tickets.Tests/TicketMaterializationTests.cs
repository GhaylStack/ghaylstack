using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Tickets.Tests;

public sealed class TicketMaterializationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadingChildrenUpdatesTheSameReadOnlyView(bool materializing)
    {
        // Use the real relational model and EF collection accessors without opening a connection.
        var tenants = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var tenant = new AppTenantInfo("one", "One", null, "test@example.invalid", null);
        tenants.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
        var options = new DbContextOptionsBuilder<TicketsDbContext>().UseNpgsql().Options;
        using var database = new TicketsDbContext(
            tenants, options, Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
        var entity = database.Model.FindEntityType(typeof(Ticket))!;
        var author = Guid.NewGuid();
        var ticket = Ticket.Create("T-3", "Subject", null, TicketPriority.Medium, author, null);
        var other = Ticket.Create("T-4", "Source", null, TicketPriority.Medium, author, null);
        other.AddComment(author, "Answer");
        var comment = Assert.Single(other.Comments);
        var target = new SlaTarget();
        var comments = ticket.Comments;
        var targets = ticket.SlaTargets;

        var commentLink = entity.FindNavigation(nameof(Ticket.Comments))!.GetCollectionAccessor()!;
        var targetLink = entity.FindNavigation(nameof(Ticket.SlaTargets))!.GetCollectionAccessor()!;
        Assert.True(commentLink.Add(ticket, comment, materializing));
        Assert.True(targetLink.Add(ticket, target, materializing));

        Assert.Same(comment, Assert.Single(comments));
        Assert.Same(target, Assert.Single(targets));
        Assert.Throws<NotSupportedException>(() => ((ICollection<TicketComment>)comments).Clear());
        Assert.Throws<NotSupportedException>(() => ((ICollection<SlaTarget>)targets).Clear());
        Assert.Single(ticket.Comments);
        Assert.Single(ticket.SlaTargets);
    }
}
