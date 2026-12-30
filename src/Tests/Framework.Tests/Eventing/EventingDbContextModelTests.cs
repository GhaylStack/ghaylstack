using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Inbox;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Persistence;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public class EventingDbContextModelTests
{
    [Fact]
    public void Maps_OutboxMessages_To_Framework_Schema()
    {
        using var database = CreateContext();
        var mapping = database.Model.FindEntityType(typeof(OutboxMessage)).ShouldNotBeNull();
        mapping.GetSchema().ShouldBe(EventingConstants.SchemaName);
        mapping.GetTableName().ShouldBe("OutboxMessages");
    }

    [Fact]
    public void Outbox_Has_Claim_Index_For_Pending_Scan()
    {
        using var database = CreateContext();
        var mapping = database.Model.FindEntityType(typeof(OutboxMessage)).ShouldNotBeNull();
        var names = mapping.GetIndexes().Select(index => index.GetDatabaseName());
        names.Contains("IX_OutboxMessages_Pending").ShouldBeTrue();
    }

    [Fact]
    public void Maps_InboxMessages_To_Framework_Schema()
    {
        using var database = CreateContext();
        var mapping = database.Model.FindEntityType(typeof(InboxMessage)).ShouldNotBeNull();
        mapping.GetSchema().ShouldBe(EventingConstants.SchemaName);
        mapping.GetTableName().ShouldBe("InboxMessages");
    }

    [Fact]
    public void Outbox_And_Inbox_Are_Not_Tenant_Filtered()
    {
        using var database = CreateContext();
        var model = database.Model;
        model.FindEntityType(typeof(OutboxMessage))!.GetDeclaredQueryFilters().ShouldBeEmpty();
        model.FindEntityType(typeof(InboxMessage))!.GetDeclaredQueryFilters().ShouldBeEmpty();
    }

    private static EventingDbContext CreateContext()
    {
        // Npgsql builds the relational model without opening a server connection.
        var provider = new DbContextOptionsBuilder<EventingDbContext>()
            .UseNpgsql("Host=arch;Database=arch;Username=arch;Password=arch")
            .Options;
        return new EventingDbContext(
            EventingTestContext.Tenant(),
            provider,
            EventingTestContext.Settings(),
            EventingTestContext.Host());
    }
}
