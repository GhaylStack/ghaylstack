using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Contracts.Dtos;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace GhaylStack.Tests.Tickets.Acceptance;

public sealed class TicketProjectionContractTests
{
    private static readonly Guid Reporter = new("00000000-0000-4000-8000-000000000011");
    private static readonly Guid Assignee = new("00000000-0000-4000-8000-000000000022");
    private static readonly Guid Author = new("00000000-0000-4000-8000-000000000033");
    private static readonly Guid Policy = new("00000000-0000-4000-8000-000000000044");
    private static readonly Guid Unit = new("00000000-0000-4000-8000-000000000055");
    private static readonly DateTime Created = new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc).AddTicks(79);
    private static readonly DateTime Due = Created.AddDays(1);

    // Bind once through the declaring assembly. Calling delegates preserves direct exception types.
    private static readonly Type Mappings = typeof(Ticket).Assembly.GetType(
        "GhaylStack.Modules.Tickets.Domain.TicketMappings", throwOnError: true)!;
    private static readonly Func<Ticket, int, DateTime, TicketDto> Project =
        Mappings.GetMethod("ToDto", [typeof(Ticket), typeof(int), typeof(DateTime)])!
            .CreateDelegate<Func<Ticket, int, DateTime, TicketDto>>();
    private static readonly Func<TicketComment, TicketCommentDto> ProjectComment =
        Mappings.GetMethod("ToDto", [typeof(TicketComment)])!
            .CreateDelegate<Func<TicketComment, TicketCommentDto>>();

    [Fact]
    public void ExtensionsKeepTheirInternalContainerAndPublicSignatures()
    {
        Assert.True(Mappings.IsNotPublic && Mappings.IsAbstract && Mappings.IsSealed);
        AssertExtension(Project, "t", "commentCount", "now");
        AssertExtension(ProjectComment, "c");
    }

    [Fact]
    public void NullReceiversThrowAtTheCallSite()
    {
        Assert.Throws<NullReferenceException>(() => Project(null!, 0, Due));
        Assert.Throws<NullReferenceException>(() => ProjectComment(null!));
    }

    [Fact]
    public void FreshTicketKeepsNullsAndExposesOnlyTheReadModel()
    {
        var ticket = NewTicket();
        var result = Project(ticket, 0, Due);

        Assert.Equal(ticket.Id, result.Id);
        Assert.Equal(ticket.Number, result.Number);
        Assert.Equal(ticket.Title, result.Title);
        Assert.Null(result.Description);
        Assert.Equal(ticket.Status, result.Status);
        Assert.Equal(ticket.Priority, result.Priority);
        Assert.Equal(Reporter, result.ReporterUserId);
        Assert.Null(result.AssignedToUserId);
        Assert.Null(result.ResolutionNote);
        AssertTime(Created, result.CreatedAtUtc);
        Assert.Null(result.UpdatedAtUtc);
        Assert.Null(result.ResolvedAtUtc);
        Assert.Null(result.ClosedAtUtc);
        Assert.Equal(0, result.CommentCount);
        Assert.Null(result.DeletedOnUtc);
        Assert.Null(result.DeletedBy);
        Assert.Null(result.Category);
        Assert.Null(result.Sla);
        Assert.Null(typeof(TicketDto).GetProperty("Comments"));
        Assert.Null(typeof(TicketDto).GetProperty("IsDeleted"));
        Assert.Null(typeof(TicketDto).GetProperty("TenantId"));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-19)]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(int.MaxValue)]
    public void SuppliedCountOverridesTheLoadedCollection(int count)
    {
        var ticket = NewTicket(Assignee);
        ticket.AddComment(Author, "one loaded child");
        var child = Assert.Single(ticket.Comments);
        var events = ticket.DomainEvents.ToArray();

        var first = Project(ticket, count, Due);
        var second = Project(ticket, count, Due);

        Assert.NotSame(first, second);
        Assert.Equal(count, first.CommentCount);
        Assert.Equal(count, second.CommentCount);
        Assert.Equal(Reporter, first.ReporterUserId);
        Assert.Equal(Assignee, first.AssignedToUserId);
        Assert.Same(child, Assert.Single(ticket.Comments));
        Assert.Equal(events, ticket.DomainEvents);
    }

    [Fact]
    public void PersistedValuesAreIndependentOfLifecycleAssignmentAndDeletionFlags()
    {
        using var db = NewContext();
        var ticket = NewTicket(Assignee);
        var entry = db.Entry(ticket);
        var updated = DateTime.SpecifyKind(Created.AddMinutes(11), DateTimeKind.Unspecified);
        var closed = DateTime.SpecifyKind(Created.AddMinutes(33), DateTimeKind.Local);
        var deleted = new DateTimeOffset(2003, 4, 5, 6, 7, 8, TimeSpan.FromMinutes(330)).AddTicks(49);
        entry.Property(t => t.Number).CurrentValue = "  T-007 ";
        entry.Property(t => t.Title).CurrentValue = "  عنوان\r\nTitle  ";
        entry.Property(t => t.Description).CurrentValue = string.Empty;
        entry.Property(t => t.Status).CurrentValue = (TicketStatus)97;
        entry.Property(t => t.Priority).CurrentValue = (TicketPriority)71;
        entry.Property(t => t.ResolutionNote).CurrentValue = "  partial\t";
        entry.Property(t => t.UpdatedAtUtc).CurrentValue = updated;
        entry.Property(t => t.ClosedAtUtc).CurrentValue = closed;
        entry.Property(t => t.DeletedOnUtc).CurrentValue = deleted;
        entry.Property(t => t.DeletedBy).CurrentValue = "  archive  ";
        entry.Property(t => t.Category).CurrentValue = string.Empty;
        entry.Property(t => t.IsDeleted).CurrentValue = false;
        var events = ticket.DomainEvents.ToArray();

        var result = Project(ticket, 9, Due);

        Assert.Equal(ticket.Id, result.Id);
        Assert.Equal("  T-007 ", result.Number);
        Assert.Equal("  عنوان\r\nTitle  ", result.Title);
        Assert.Equal(string.Empty, result.Description);
        Assert.Equal((TicketStatus)97, result.Status);
        Assert.Equal((TicketPriority)71, result.Priority);
        Assert.Equal(Reporter, result.ReporterUserId);
        Assert.Equal(Assignee, result.AssignedToUserId);
        Assert.Equal("  partial\t", result.ResolutionNote);
        AssertTime(Created, result.CreatedAtUtc);
        AssertTime(updated, result.UpdatedAtUtc);
        Assert.Null(result.ResolvedAtUtc);
        AssertTime(closed, result.ClosedAtUtc);
        Assert.Equal(9, result.CommentCount);
        Assert.Equal(deleted.Ticks, result.DeletedOnUtc?.Ticks);
        Assert.Equal(deleted.Offset, result.DeletedOnUtc?.Offset);
        Assert.Equal("  archive  ", result.DeletedBy);
        Assert.Equal(string.Empty, result.Category);
        Assert.Null(result.Sla);
        Assert.False(ticket.IsDeleted);
        Assert.Equal(events, ticket.DomainEvents);
    }

    [Fact]
    public void IndependentInputsWithTheSameIdKeepTheirOwnCallerAndPolicyData()
    {
        using var firstContext = NewContext("team-one");
        using var secondContext = NewContext("team-two");
        var first = NewTicket(Assignee);
        var other = Ticket.Create("T-107", "Other title", null, (TicketPriority)2, Author, null, Created.AddDays(1));
        secondContext.Entry(other).Property(t => t.Id).CurrentValue = first.Id;
        const string description = "  سياق\nDescription  ";
        firstContext.Entry(first).Property(t => t.Description).CurrentValue = description;
        firstContext.Entry(first).Property(t => t.Category).CurrentValue = "Operations";
        Pin(firstContext, first, Policy, 7, Unit);

        var original = Project(first, 6, Due);
        var independent = Project(other, 0, Due);
        var repeated = Project(first, 4, Due);

        Assert.Equal(original.Id, independent.Id);
        Assert.Equal(Reporter, original.ReporterUserId);
        Assert.Equal(description, original.Description);
        Assert.Equal("Operations", original.Category);
        Assert.Equal(Policy, original.Sla?.PolicyId);
        Assert.Equal(6, original.CommentCount);
        Assert.Equal(Author, independent.ReporterUserId);
        Assert.Equal(other.Number, independent.Number);
        Assert.Equal(other.Title, independent.Title);
        AssertTime(other.CreatedAtUtc, independent.CreatedAtUtc);
        Assert.Null(independent.AssignedToUserId);
        Assert.Null(independent.Description);
        Assert.Null(independent.Category);
        Assert.Null(independent.Sla);
        Assert.Equal(0, independent.CommentCount);
        Assert.Equal(Assignee, repeated.AssignedToUserId);
        Assert.Equal(description, repeated.Description);
        Assert.Equal("Operations", repeated.Category);
        Assert.Equal(7, repeated.Sla?.Version);
        Assert.Equal(4, repeated.CommentCount);
    }

    [Fact]
    public void EarlierResultsSurviveClosedAndReopenedState()
    {
        using var db = NewContext();
        var ticket = NewTicket(Assignee);
        var entry = db.Entry(ticket);
        var resolvedAt = Created.AddMinutes(7);
        var closedAt = Created.AddMinutes(14);
        entry.Property(t => t.Status).CurrentValue = TicketStatus.Resolved;
        entry.Property(t => t.ResolvedAtUtc).CurrentValue = resolvedAt;
        entry.Property(t => t.ResolutionNote).CurrentValue = "finished";
        var resolved = Project(ticket, 2, Due);

        entry.Property(t => t.Status).CurrentValue = TicketStatus.Closed;
        entry.Property(t => t.ClosedAtUtc).CurrentValue = closedAt;
        var closed = Project(ticket, 3, Due);

        entry.Property(t => t.Status).CurrentValue = TicketStatus.Open;
        entry.Property(t => t.ClosedAtUtc).CurrentValue = null;
        entry.Property(t => t.ResolvedAtUtc).CurrentValue = null;
        entry.Property(t => t.ResolutionNote).CurrentValue = null;
        entry.Property(t => t.AssignedToUserId).CurrentValue = null;
        entry.Property(t => t.Title).CurrentValue = "reopened";
        var reopened = Project(ticket, 4, Due);

        Assert.Equal(TicketStatus.Resolved, resolved.Status);
        AssertTime(resolvedAt, resolved.ResolvedAtUtc);
        Assert.Null(resolved.ClosedAtUtc);
        Assert.Equal("finished", resolved.ResolutionNote);
        Assert.Equal(2, resolved.CommentCount);
        Assert.Equal(TicketStatus.Closed, closed.Status);
        AssertTime(resolvedAt, closed.ResolvedAtUtc);
        AssertTime(closedAt, closed.ClosedAtUtc);
        Assert.Equal(Assignee, closed.AssignedToUserId);
        Assert.Equal("Initial title", closed.Title);
        Assert.Equal(TicketStatus.Open, reopened.Status);
        Assert.Null(reopened.AssignedToUserId);
        Assert.Null(reopened.ResolutionNote);
        Assert.Null(reopened.ResolvedAtUtc);
        Assert.Null(reopened.ClosedAtUtc);
        Assert.Equal("reopened", reopened.Title);
    }

    [Fact]
    public void LiveCommentOnUnassignedTicketMapsItsOwnIdentityAndAuthor()
    {
        var ticket = NewTicket();
        ticket.AddComment(Author, "visible comment");
        var comment = Assert.Single(ticket.Comments);
        var result = ProjectComment(comment);

        Assert.Equal(comment.Id, result.Id);
        Assert.Equal(ticket.Id, result.TicketId);
        Assert.Equal(Author, result.AuthorUserId);
        Assert.Equal("visible comment", result.Body);
        AssertTime(comment.CreatedAtUtc, result.CreatedAtUtc);
        Assert.NotSame(result, ProjectComment(comment));
    }

    [Fact]
    public void DeletedCommentProjectsIndependentlyAndKeepsItsOriginalTextAndTime()
    {
        using var db = NewContext();
        var ticket = NewTicket(Assignee);
        ticket.AddComment(Author, "initial");
        var child = Assert.Single(ticket.Comments);
        const string body = " \tرسالة\r\ncomment  ";
        var timestamp = DateTime.SpecifyKind(Created.AddTicks(127), DateTimeKind.Unspecified);
        var entry = db.Entry(child);
        entry.Property(c => c.Body).CurrentValue = body;
        entry.Property(c => c.CreatedAtUtc).CurrentValue = timestamp;
        entry.Property(c => c.IsDeleted).CurrentValue = true;
        var events = ticket.DomainEvents.ToArray();

        var result = ProjectComment(child);
        Assert.True(child.IsDeleted);
        Assert.Equal(body, child.Body);
        entry.Property(c => c.Body).CurrentValue = string.Empty;
        entry.Property(c => c.CreatedAtUtc).CurrentValue = Due;
        var later = ProjectComment(child);

        Assert.NotSame(result, later);
        Assert.NotEqual(child.Id, ticket.Id);
        Assert.Equal(child.Id, result.Id);
        Assert.Equal(ticket.Id, result.TicketId);
        Assert.Equal(Author, result.AuthorUserId);
        Assert.Equal(body, result.Body);
        AssertTime(timestamp, result.CreatedAtUtc);
        Assert.Equal(string.Empty, later.Body);
        AssertTime(Due, later.CreatedAtUtc);
        Assert.Equal(events, ticket.DomainEvents);
        Assert.Equal(new[] { "AuthorUserId", "Body", "CreatedAtUtc", "Id", "TicketId" },
            typeof(TicketCommentDto).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void DeletedTicketPreservesStandaloneCategoryWithoutInventingTombstoneFields()
    {
        using var db = NewContext();
        var ticket = NewTicket();
        db.Entry(ticket).Property(t => t.IsDeleted).CurrentValue = true;
        db.Entry(ticket).Property(t => t.Category).CurrentValue = "hardware";

        var result = Project(ticket, 0, Due);

        Assert.Equal(ticket.Id, result.Id);
        Assert.Equal("hardware", result.Category);
        Assert.Null(result.Sla);
        Assert.Null(result.DeletedOnUtc);
        Assert.Null(result.DeletedBy);
        Assert.True(ticket.IsDeleted);
    }

    [Fact]
    public void MissingPolicyIgnoresOrphanedMetadataAndTargets()
    {
        using var db = NewContext();
        var ticket = NewTicket();
        var events = ticket.DomainEvents.ToArray();
        db.Entry(ticket).Property(t => t.Category).CurrentValue = "  الدعم  ";
        db.Entry(ticket).Property(t => t.SlaVersion).CurrentValue = 4;
        db.Entry(ticket).Property(t => t.SlaUnitId).CurrentValue = Unit;
        var orphan = AddTarget(db, ticket, "reply", Due, Author);

        var result = Project(ticket, 0, Due.AddTicks(1));

        Assert.Null(result.Sla);
        Assert.Equal("  الدعم  ", result.Category);
        Assert.Same(orphan, Assert.Single(ticket.SlaTargets));
        Assert.Null(orphan.BreachedAtUtc);
        Assert.Equal(events, ticket.DomainEvents);
    }

    [Fact]
    public void ZeroValuedPolicyKeysAndVersionStillProduceAnEmptySnapshot()
    {
        using var db = NewContext();
        var ticket = NewTicket();
        Pin(db, ticket, Guid.Empty, 0, Guid.Empty);

        var empty = Assert.IsType<TicketSlaDto>(Project(ticket, 0, Due).Sla);
        Assert.Equal(Guid.Empty, empty.PolicyId);
        Assert.Equal(0, empty.Version);
        Assert.Equal(Guid.Empty, empty.UnitId);
        Assert.Empty(empty.Targets);

        AddTarget(db, ticket, "reply", Due, null);
        var populated = Assert.IsType<TicketSlaDto>(Project(ticket, 0, Due).Sla);
        Assert.Single(populated.Targets);
        Assert.Empty(empty.Targets);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void IncompletePinnedPolicyThrowsWithoutRepairingOrMutatingTheTicket(bool hasVersion, bool hasUnit)
    {
        using var db = NewContext();
        var ticket = NewTicket();
        int? version = hasVersion ? 2 : null;
        Guid? unit = hasUnit ? Unit : null;
        Pin(db, ticket, Policy, version, unit);
        var target = AddTarget(db, ticket, "first", Due, null);
        var events = ticket.DomainEvents.ToArray();

        Assert.Throws<InvalidOperationException>(() => Project(ticket, 5, Due.AddTicks(1)));

        Assert.Equal(Policy, ticket.SlaPolicyId);
        Assert.Equal(version, ticket.SlaVersion);
        Assert.Equal(unit, ticket.SlaUnitId);
        Assert.Same(target, Assert.Single(ticket.SlaTargets));
        Assert.Null(target.BreachedAtUtc);
        Assert.Equal(events, ticket.DomainEvents);
    }

    [Theory]
    [InlineData(-1, null, false, "Pending")]
    [InlineData(0, null, false, "Pending")]
    [InlineData(1, null, false, "Breached")]
    [InlineData(1, -1, false, "Met")]
    [InlineData(1, 0, false, "Met")]
    [InlineData(-1, 1, false, "Breached")]
    [InlineData(1, 1, false, "Breached")]
    [InlineData(-1, null, true, "Breached")]
    [InlineData(0, -1, true, "Breached")]
    [InlineData(1, 0, true, "Breached")]
    public void TargetHonorsDeadlineTicksCompletionAndRecordedBreach(
        int nowTicks, int? actualTicks, bool recorded, string status)
    {
        using var db = NewContext();
        var ticket = NewTicket();
        Pin(db, ticket, Policy, 13, Unit);
        var target = AddTarget(db, ticket, "  reply  ", Due, Author);
        DateTime? actual = actualTicks is int ticks
            ? DateTime.SpecifyKind(Due.AddTicks(ticks), DateTimeKind.Unspecified) : null;
        DateTime? breach = recorded ? DateTime.SpecifyKind(Due.AddMinutes(-1), DateTimeKind.Local) : null;
        db.Entry(target).Property(t => t.ActualAtUtc).CurrentValue = actual;
        db.Entry(target).Property(t => t.BreachedAtUtc).CurrentValue = breach;
        var events = ticket.DomainEvents.ToArray();

        var result = Project(ticket, 12, Due.AddTicks(nowTicks));

        var snapshot = Assert.IsType<TicketSlaDto>(result.Sla);
        Assert.Equal(Policy, snapshot.PolicyId);
        Assert.Equal(13, snapshot.Version);
        Assert.Equal(Unit, snapshot.UnitId);
        Assert.Null(result.Category);
        var projected = Assert.Single(snapshot.Targets);
        Assert.Equal("  reply  ", projected.Kind);
        AssertTime(Due, projected.DueAtUtc);
        AssertTime(actual, projected.ActualAtUtc);
        AssertTime(breach, projected.BreachedAtUtc);
        Assert.Equal("  notify  ", projected.Escalation);
        Assert.Equal(Author, projected.RecipientId);
        Assert.Equal(status, projected.Status);
        AssertTime(actual, target.ActualAtUtc);
        AssertTime(breach, target.BreachedAtUtc);
        Assert.Equal(events, ticket.DomainEvents);
    }

    [Fact]
    public void TargetsUseStableCurrentCultureOrderWithoutReorderingTheSource()
    {
        using var db = NewContext();
        var ticket = NewTicket();
        Pin(db, ticket, Policy, 2, Unit);
        var last = AddTarget(db, ticket, "ä", Due.AddTicks(-2), null);
        var firstTie = AddTarget(db, ticket, "alpha", Due.AddTicks(2), Assignee);
        var middle = AddTarget(db, ticket, "Zulu", Due, null);
        var secondTie = AddTarget(db, ticket, "alpha", Due.AddTicks(-1), Reporter);
        var beforeLast = AddTarget(db, ticket, "å", Due.AddTicks(1), Author);
        var culture = CultureInfo.CurrentCulture;
        TicketDto result;
        try
        {
            // Swedish orders these names as alpha, Zulu, å, ä.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("sv-SE");
            result = Project(ticket, 0, Due);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        var targets = Assert.IsType<TicketSlaDto>(result.Sla).Targets;
        Assert.Collection(targets,
            row => AssertTarget(row, "alpha", Assignee, 2, "Pending"),
            row => AssertTarget(row, "alpha", Reporter, -1, "Breached"),
            row => AssertTarget(row, "Zulu", null, 0, "Pending"),
            row => AssertTarget(row, "å", Author, 1, "Pending"),
            row => AssertTarget(row, "ä", null, -2, "Breached"));
        Assert.Collection(ticket.SlaTargets,
            row => Assert.Same(last, row),
            row => Assert.Same(firstTie, row),
            row => Assert.Same(middle, row),
            row => Assert.Same(secondTie, row),
            row => Assert.Same(beforeLast, row));
    }

    [Fact]
    public void RepeatedCallsUseTheSuppliedInstantAndOwnIndependentMaterializedSnapshots()
    {
        using var db = NewContext();
        var ticket = NewTicket();
        Pin(db, ticket, Policy, 5, Unit);
        var target = AddTarget(db, ticket, "first", Due, null);
        var onTime = Assert.IsType<TicketSlaDto>(Project(ticket, 0, Due).Sla);
        var late = Assert.IsType<TicketSlaDto>(Project(ticket, 0, Due.AddTicks(1)).Sla);
        Assert.NotSame(onTime, late);
        Assert.NotSame(onTime.Targets, late.Targets);
        Assert.Null(target.BreachedAtUtc);

        db.Entry(target).Property(t => t.ActualAtUtc).CurrentValue = Due;
        db.Entry(target).Property(t => t.RecipientId).CurrentValue = Author;
        db.Entry(ticket).Property(t => t.SlaVersion).CurrentValue = 6;
        AddTarget(db, ticket, "second", Due, Assignee);
        var completed = Assert.IsType<TicketSlaDto>(Project(ticket, 0, Due.AddYears(10)).Sla);

        Assert.Equal(5, onTime.Version);
        Assert.Equal(5, late.Version);
        AssertTarget(Assert.Single(onTime.Targets), "first", null, 0, "Pending");
        AssertTarget(Assert.Single(late.Targets), "first", null, 0, "Breached");
        Assert.Equal(6, completed.Version);
        Assert.Collection(completed.Targets,
            row =>
            {
                Assert.Equal("Met", row.Status);
                Assert.Equal(Author, row.RecipientId);
                AssertTime(Due, row.ActualAtUtc);
                Assert.Null(row.BreachedAtUtc);
            },
            row => AssertTarget(row, "second", Assignee, 0, "Breached"));
    }

    private static void AssertTarget(SlaTargetDto row, string kind, Guid? recipient, int dueTicks, string status)
    {
        Assert.Equal(kind, row.Kind);
        Assert.Equal(recipient, row.RecipientId);
        AssertTime(Due.AddTicks(dueTicks), row.DueAtUtc);
        Assert.Null(row.ActualAtUtc);
        Assert.Null(row.BreachedAtUtc);
        Assert.Equal("  notify  ", row.Escalation);
        Assert.Equal(status, row.Status);
    }

    private static void AssertExtension(Delegate callback, params string[] parameterNames)
    {
        var method = callback.Method;
        Assert.True(method.IsPublic && method.IsStatic);
        Assert.True(method.IsDefined(typeof(ExtensionAttribute)));
        Assert.Equal(callback.GetType().GetGenericArguments(),
            method.GetParameters().Select(p => p.ParameterType).Append(method.ReturnType));
        Assert.Equal(parameterNames, method.GetParameters().Select(p => p.Name));
    }

    private static void AssertTime(DateTime? expected, DateTime? actual)
    {
        Assert.Equal(expected?.Ticks, actual?.Ticks);
        Assert.Equal(expected?.Kind, actual?.Kind);
    }

    private static Ticket NewTicket(Guid? assignee = null) =>
        Ticket.Create("T-106", "Initial title", null, (TicketPriority)1, Reporter, assignee, Created);

    private static void Pin(TicketsDbContext db, Ticket ticket, Guid policy, int? version, Guid? unit)
    {
        var entry = db.Entry(ticket);
        entry.Property(t => t.SlaPolicyId).CurrentValue = policy;
        entry.Property(t => t.SlaVersion).CurrentValue = version;
        entry.Property(t => t.SlaUnitId).CurrentValue = unit;
    }

    private static SlaTarget AddTarget(TicketsDbContext db, Ticket ticket, string kind, DateTime due, Guid? recipient)
    {
        var target = new SlaTarget();
        var entry = db.Entry(target);
        entry.Property(t => t.Kind).CurrentValue = kind;
        entry.Property(t => t.DueAtUtc).CurrentValue = due;
        entry.Property(t => t.Escalation).CurrentValue = "  notify  ";
        entry.Property(t => t.RecipientId).CurrentValue = recipient;
        var navigation = db.Entry(ticket).Collection(t => t.SlaTargets).Metadata;
        navigation.GetCollectionAccessor()!.Add(ticket, target, forMaterialization: true);
        return target;
    }

    private static TicketsDbContext NewContext(string tenant = "tickets-303") => new(
        new TenantAccessor(tenant),
        new DbContextOptionsBuilder<TicketsDbContext>().UseNpgsql().Options,
        Options.Create(new DatabaseOptions()),
        new TestHost());

    private sealed class TenantAccessor(string tenant) : IMultiTenantContextAccessor<AppTenantInfo>
    {
        public IMultiTenantContext<AppTenantInfo> MultiTenantContext { get; } =
            new MultiTenantContext<AppTenantInfo>(new AppTenantInfo { Id = tenant, Identifier = tenant });
        IMultiTenantContext IMultiTenantContextAccessor.MultiTenantContext => MultiTenantContext;
    }

    private sealed class TestHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Tickets.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
