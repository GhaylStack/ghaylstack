using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Framework.Core;

/// <summary>Locates the Core assembly for registration and discovery.</summary>
[SuppressMessage("Design", "CA1040", Justification = "Consumers locate the Core assembly through this marker without implementing any members.")]
public interface IGhaylCore;
