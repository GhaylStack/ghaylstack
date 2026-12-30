namespace GhaylStack.Framework.Web.OpenApi;

/// <summary>Metadata and document names for the API descriptions published by the host.</summary>
public sealed class OpenApiOptions
{
    public required string Title { get; init; }

    /// <summary>Version text displayed in a document's metadata.</summary>
    public string Version { get; init; } = "v1";

    public required string Description { get; init; }

    /// <summary>Optional document names used during API registration.</summary>
    public string[]? Versions { get; init; }

    public ContactOptions? Contact { get; init; }

    public LicenseOptions? License { get; init; }

    public sealed class ContactOptions
    {
        public string? Name { get; init; }

        public Uri? Url { get; init; }

        public string? Email { get; init; }
    }

    public sealed class LicenseOptions
    {
        public string? Name { get; init; }

        public Uri? Url { get; init; }
    }
}
