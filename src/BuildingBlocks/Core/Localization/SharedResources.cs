using System.Diagnostics.CodeAnalysis;

namespace GhaylStack.Framework.Core.Localization;

/// <summary>Identifies the shared resource catalog for localization lookups.</summary>
[SuppressMessage("Major Code Smell", "S2094", Justification = "The resource manager uses this exact class name and namespace to locate the shared catalog.")]
public sealed class SharedResources;
