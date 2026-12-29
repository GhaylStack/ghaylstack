using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Framework.Core.Domain;

/// <summary>
/// Identifies shared data explicitly exempt from the tenant filter.
/// Applying this marker requires a review of the entity's ownership.
/// </summary>
[SuppressMessage("Design", "CA1040", Justification = "The tenant filter checks for the explicit presence of this marker.")]
public interface IGlobalEntity;
