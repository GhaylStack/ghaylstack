using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Persistence.Inteceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Tests.Persistence;

public sealed class AuditOwnershipContractTests
{
    private readonly ICurrentUser _actor = Substitute.For<ICurrentUser>();
    private readonly AuditClock _clock = new();

    private AuditableEntitySaveChangesInterceptor CreateAudit() => new(_actor, _clock);

    [Fact]
    public async Task CancellationPrecedesEventValidationAndLeavesTrackedRowsUntouched()
    {
        var audit = CreateAudit();
        using var store = new AuditStore(audit);
        var row = store.Add(new Document()).Entity;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await stop.CancelAsync();

        async Task SaveAsync(DbContextEventData data)
        {
            await audit.SavingChangesAsync(data, default, stop.Token);
        }

        var missing = await Assert.ThrowsAsync<OperationCanceledException>(() => SaveAsync(null!));
        var tracked = await Assert.ThrowsAsync<OperationCanceledException>(() => SaveAsync(Starting(store)));

        Assert.Equal(stop.Token, missing.CancellationToken);
        Assert.Equal(stop.Token, tracked.CancellationToken);
        Assert.Equal(default, row.CreatedOnUtc);
        Assert.Equal(0, _clock.Reads);
        Assert.Empty(_actor.ReceivedCalls());
    }

    [Fact]
    public void MissingEventDataIsRejectedButMissingContextPreservesSuppression()
    {
        var audit = CreateAudit();
        var incoming = InterceptionResult<int>.SuppressWithResult(17);

        Assert.Throws<ArgumentNullException>("eventData", () => audit.SavingChanges(null!, default));
        Assert.Equal(17, audit.SavingChanges(Starting(null), incoming).Result);
        Assert.Equal(0, _clock.Reads);
        Assert.Empty(_actor.ReceivedCalls());
    }

    [Fact]
    public async Task AsyncSaveRejectsMissingEventDataButSkipsMissingContext()
    {
        var audit = CreateAudit();
        var token = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<ArgumentNullException>("eventData",
            () => audit.SavingChangesAsync(null!, default, token).AsTask());
        Assert.False((await audit.SavingChangesAsync(Starting(null), default, token)).HasResult);
        Assert.Equal(0, _clock.Reads);
        Assert.Empty(_actor.ReceivedCalls());
    }

    [Fact]
    public async Task AlreadySuppressedSaveStillStampsTheRowAndKeepsTheSubstitutedCount()
    {
        var audit = CreateAudit();
        using var store = new AuditStore(audit);
        var row = store.Add(new Document()).Entity;
        var incoming = InterceptionResult<int>.SuppressWithResult(23);

        var result = await audit.SavingChangesAsync(Starting(store), incoming, TestContext.Current.CancellationToken);

        Assert.Equal(23, result.Result);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(1), row.CreatedOnUtc);
    }

    [Fact]
    public async Task SameContextReentrySkipsStampingAndAllowsRetryAfterFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var audit = CreateAudit();
        using var store = new AuditStore(audit);
        await store.InitializeAsync(token);
        var row = store.Add(new Document()).Entity;
        var start = Starting(store);
        var failure = new InvalidOperationException("Clock interrupted");
        _clock.OnFirstRead = () =>
        {
            var result = audit.SavingChanges(start, InterceptionResult<int>.SuppressWithResult(0));
            Assert.Equal(0, result.Result);
            Assert.Equal(default, row.CreatedOnUtc);
            throw failure;
        };

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveChangesAsync(token)));
        Assert.Equal(1, _clock.Reads);
        Assert.Empty(_actor.ReceivedCalls());

        await store.SaveChangesAsync(token);
        store.ChangeTracker.Clear();
        var saved = await store.Set<Document>().SingleAsync(token);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(2), saved.CreatedOnUtc);
    }

    [Fact]
    public void NestedSaveOnADistinctValueEqualContextStillStampsItsRow()
    {
        var audit = CreateAudit();
        using var outer = new AuditStore(audit);
        using var inner = new AuditStore(audit);
        outer.Database.OpenConnection();
        inner.Database.OpenConnection();
        outer.Database.EnsureCreated();
        inner.Database.EnsureCreated();
        outer.Add(new Document());
        inner.Add(new Document());
        _clock.OnFirstRead = () => inner.SaveChanges();

        outer.SaveChanges();

        outer.ChangeTracker.Clear();
        inner.ChangeTracker.Clear();
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(1), outer.Set<Document>().Single().CreatedOnUtc);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(2), inner.Set<Document>().Single().CreatedOnUtc);
    }

    [Fact]
    public async Task RemovingANestedOwnedMemberStampsItsRoot()
    {
        var token = TestContext.Current.CancellationToken;
        using var store = new AuditStore(CreateAudit());
        await store.InitializeAsync(token);
        var details = new Details();
        details.Lines.Add(new Line { Id = 1 });
        store.Add(new Document { Details = details });
        await store.SaveChangesAsync(token);

        details.Lines.Clear();
        await store.SaveChangesAsync(token);
        store.ChangeTracker.Clear();

        var saved = await store.Set<Document>().SingleAsync(token);
        Assert.Empty(Assert.IsType<Details>(saved.Details).Lines);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(2), saved.LastModifiedOnUtc);
    }

    [Fact]
    public async Task SoftDeletePersistsThePendingScalarEditWithoutStampingAModification()
    {
        var token = TestContext.Current.CancellationToken;
        using var store = new AuditStore(CreateAudit());
        await store.InitializeAsync(token);
        var row = store.Add(new Document { Title = "Draft" }).Entity;
        await store.SaveChangesAsync(token);

        var reviewer = Guid.NewGuid();
        _actor.IsAuthenticated().Returns(true);
        _actor.GetUserId().Returns(reviewer);
        row.Title = "Withdrawn";
        store.Remove(row);
        await store.SaveChangesAsync(token);
        store.ChangeTracker.Clear();

        var saved = await store.Set<Document>().SingleAsync(token);
        Assert.Equal("Withdrawn", saved.Title);
        Assert.True(saved.IsDeleted);
        Assert.Equal(reviewer.ToString(), saved.DeletedBy);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(2), saved.DeletedOnUtc);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddMinutes(1), saved.CreatedOnUtc);
        Assert.Null(saved.CreatedBy);
        Assert.Null(saved.LastModifiedBy);
        Assert.Null(saved.LastModifiedOnUtc);
    }

    private static DbContextEventData Starting(DbContext? context)
    {
        var options = Substitute.For<ILoggingOptions>();
        options.WarningsConfiguration.Returns(new WarningsConfiguration());
        var definition = new EventDefinition(options, CoreEventId.SaveChangesStarting, LogLevel.Debug,
            nameof(CoreEventId.SaveChangesStarting),
            static level => LoggerMessage.Define(level, CoreEventId.SaveChangesStarting, "Saving changes"));
        return new DbContextEventData(definition, static (_, _) => "Saving changes", context);
    }

    private sealed class AuditClock : TimeProvider
    {
        public int Reads { get; private set; }
        public Action? OnFirstRead { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            var instant = DateTimeOffset.UnixEpoch.AddMinutes(++Reads);
            if (Reads == 1)
            {
                OnFirstRead?.Invoke();
            }

            return instant;
        }
    }

    private sealed class AuditStore(IInterceptor audit) : DbContext
    {
        // Force a collision for guards that compare contexts by value.
        public override bool Equals(object? obj) => obj is AuditStore;
        public override int GetHashCode() => typeof(AuditStore).GetHashCode();

        public async Task InitializeAsync(CancellationToken cancellationToken)
        {
            await Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseSqlite("Data Source=:memory:").AddInterceptors(audit);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var details = modelBuilder.Entity<Document>().OwnsOne(row => row.Details);
            details.ToTable("DocumentDetails");
            details.OwnsMany(row => row.Lines).Property(line => line.Id).ValueGeneratedNever();
        }
    }

    internal sealed class Document : IAuditableEntity, ISoftDeletable
    {
        public int Id { get; private set; }
        public string Title { get; set; } = string.Empty;
        public Details? Details { get; init; }
        public DateTimeOffset CreatedOnUtc { get; private set; }
        public string? CreatedBy { get; private set; }
        public DateTimeOffset? LastModifiedOnUtc { get; private set; }
        public string? LastModifiedBy { get; private set; }
        public bool IsDeleted { get; private set; }
        public DateTimeOffset? DeletedOnUtc { get; private set; }
        public string? DeletedBy { get; private set; }
    }

    internal sealed class Details
    {
        public List<Line> Lines { get; } = [];
    }

    internal sealed class Line
    {
        public int Id { get; init; }
    }
}
