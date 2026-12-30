using GhaylStack.Framework.Core.Domain;
using Shouldly;
using Xunit;

namespace Framework.Tests.Core;

public sealed class DomainTests
{
    private sealed class Draft : BaseEntity<Guid>
    {
        public Draft(Guid id) => Id = id;

        public void Raise(IDomainEvent change) => AddDomainEvent(change);
    }

    private sealed class Folder : AggregateRoot<int>
    {
        public Folder(int id) => Id = id;
    }

    private sealed record DraftSaved(
        Guid EventId,
        DateTimeOffset OccurredOnUtc,
        string? CorrelationId = null,
        string? TenantId = null)
        : DomainEvent(EventId, OccurredOnUtc, CorrelationId, TenantId)
    {
        public static DraftSaved NewSave() =>
            DomainEvent.Create(static (id, when) => new DraftSaved(id, when));
    }

    [Fact]
    public void BaseEntity_Should_ExposeId_When_Constructed()
    {
        var assignedId = Guid.NewGuid();
        var draft = new Draft(assignedId);

        draft.Id.ShouldBe(assignedId);
        draft.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void AddDomainEvent_Should_AppendEvent_When_Raised()
    {
        var draft = new Draft(Guid.NewGuid());
        var saved = DraftSaved.NewSave();

        draft.Raise(saved);

        var pending = draft.DomainEvents;
        pending.Count.ShouldBe(1);
        pending.ShouldContain(saved);
    }

    [Fact]
    public void ClearDomainEvents_Should_EmptyCollection_When_EventsExist()
    {
        var draft = new Draft(Guid.NewGuid());
        draft.Raise(DraftSaved.NewSave());
        draft.Raise(DraftSaved.NewSave());

        draft.ClearDomainEvents();

        draft.DomainEvents.ShouldBeEmpty();
    }

    [Fact]
    public void AggregateRoot_Should_InheritBaseEntityBehavior_When_Constructed()
    {
        var folder = new Folder(42);

        folder.Id.ShouldBe(42);
        folder.ShouldBeAssignableTo<BaseEntity<int>>();
        folder.ShouldBeAssignableTo<IHasDomainEvents>();
    }

    [Fact]
    public void Create_Should_GenerateIdAndTimestamp_When_FactoryInvoked()
    {
        static DraftSaved WithContext(Guid eventId, DateTimeOffset timestamp) =>
            new(eventId, timestamp, CorrelationId: "corr", TenantId: "tenant");

        var earliest = DateTimeOffset.UtcNow.AddSeconds(-1);
        var saved = DomainEvent.Create(WithContext);

        saved.EventId.ShouldNotBe(Guid.Empty);
        saved.OccurredOnUtc.ShouldBeGreaterThan(earliest);
        saved.CorrelationId.ShouldBe("corr");
        saved.TenantId.ShouldBe("tenant");
    }

    [Fact]
    public void Create_Should_Throw_When_FactoryIsNull()
    {
        static void CreateWithoutFactory() => DomainEvent.Create<DraftSaved>(null!);

        Should.Throw<ArgumentNullException>(CreateWithoutFactory);
    }

    [Fact]
    public void DomainEvent_Should_SupportValueEquality_When_FieldsMatch()
    {
        var eventId = Guid.NewGuid();
        var timestamp = DateTimeOffset.UtcNow;
        DraftSaved Rehydrate() => new(eventId, timestamp, "c", "t");

        var recorded = Rehydrate();
        var replayed = Rehydrate();

        replayed.ShouldBe(recorded);
    }
}
