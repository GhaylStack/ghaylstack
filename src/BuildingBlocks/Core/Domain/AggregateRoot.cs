namespace GhaylStack.Framework.Core.Domain;

/// <summary>Base type for entities that own an aggregate's consistency boundary.</summary>
public abstract class AggregateRoot<TId> : BaseEntity<TId>;
