using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace GhaylStack.Modules.Auditing.Contracts;

/// <summary>HTTP audit settings for a single configuration binding.</summary>
public sealed class AuditHttpOptions
{
    private static class Defaults
    {
        internal const int RequestBytes = 8_192;
        internal const int ResponseBytes = 16_384;

        internal static readonly ImmutableArray<string> MediaTypes =
        [
            "application/json",
            "application/problem+json"
        ];

        internal static readonly ImmutableArray<string> ExcludedPrefixes =
        [
            "/_framework",
            "/health",
            "/metrics",
            "/openapi",
            "/scalar",
            "/swagger"
        ];
    }

    /// <summary>Starts with body previews enabled and independent, editable filters.</summary>
    public AuditHttpOptions()
    {
        CaptureBodies = true;
        MaxRequestBytes = Defaults.RequestBytes;
        MaxResponseBytes = Defaults.ResponseBytes;
        AllowedContentTypes = CreateFilter(Defaults.MediaTypes);
        ExcludePathStartsWith = CreateFilter(Defaults.ExcludedPrefixes);
        MinExceptionSeverity = AuditSeverity.Error;
    }

    /// <summary>Media types eligible for body capture.</summary>
    public HashSet<string> AllowedContentTypes { get; }

    /// <summary>Path prefixes excluded from HTTP auditing.</summary>
    public HashSet<string> ExcludePathStartsWith { get; }

    /// <summary>Controls whether eligible bodies are captured.</summary>
    public bool CaptureBodies { get; set; }

    /// <summary>Byte limit for a request preview.</summary>
    public int MaxRequestBytes { get; set; }

    /// <summary>Byte limit for a response preview.</summary>
    public int MaxResponseBytes { get; set; }

    /// <summary>Lowest severity at which an exception is published.</summary>
    public AuditSeverity MinExceptionSeverity { get; set; }

    private static HashSet<string> CreateFilter(ImmutableArray<string> entries)
    {
        var filter = new HashSet<string>(entries.Length, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            filter.Add(entry);
        }

        return filter;
    }
}
