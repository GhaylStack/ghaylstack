using System.Globalization;
using System.Resources;
using System.Text;
using Xunit;

namespace Architecture.Tests;

public sealed class ArabicCatalogContractTests
{
    [Theory]
    [InlineData("AuditingResources", 6)]
    [InlineData("BillingResources", 39)]
    [InlineData("CatalogResources", 17)]
    [InlineData("ChatResources", 10)]
    [InlineData("FilesResources", 24)]
    [InlineData("IdentityResources", 72)]
    [InlineData("MultitenancyResources", 33)]
    [InlineData("NotificationsResources", 1)]
    [InlineData("OrganizationsResources", 20)]
    [InlineData("ReportingResources", 60)]
    [InlineData("SharedResources", 68)]
    [InlineData("TicketsResources", 14)]
    [InlineData("WebhooksResources", 4)]
    [InlineData("WorkflowsResources", 2)]
    public void ArabicCatalogRendersEveryShippedMessageWithoutFallback(string catalog, int minimumKeys)
    {
        var marker = Assert.Single(CatalogParityTests.DiscoverCatalogMarkers(), type => type.Name == catalog);
        var resources = new ResourceManager(marker);
        var culture = CultureInfo.GetCultureInfo("ar-OM");
        var translations = CatalogParityTests.OwnEntries(resources, culture);
        var originals = CatalogParityTests.OwnEntries(resources, CultureInfo.InvariantCulture);
        Assert.NotNull(originals);
        Assert.NotNull(translations);
        Assert.True(originals.Count >= minimumKeys, catalog);
        Assert.Equal(originals.Keys.Order(StringComparer.Ordinal), translations.Keys.Order(StringComparer.Ordinal));

        var unreadable = new List<string>();
        foreach (var (key, source) in originals)
        {
            var message = translations[key];
            if (message == source || message.Contains("??", StringComparison.Ordinal) ||
                message.Contains('\uFFFD', StringComparison.Ordinal) ||
                !message.Any(ch => ch is >= '\u0621' and <= '\u063A' or >= '\u0641' and <= '\u064A'))
            {
                unreadable.Add(key);
            }

            var template = CompositeFormat.Parse(message);
            Assert.Equal(CompositeFormat.Parse(source).MinimumArgumentCount, template.MinimumArgumentCount);
            Assert.True(CatalogParityTests.PlaceholderIndexes(source)
                .SetEquals(CatalogParityTests.PlaceholderIndexes(message)), key);
            Assert.Equal(message, resources.GetString(key, culture));
            Assert.Equal(source, resources.GetString(key, CultureInfo.GetCultureInfo("en-US")));
        }

        Assert.True(unreadable.Count == 0,
            $"{catalog} has {unreadable.Count} unreadable Arabic messages. Keys include {string.Join(", ", unreadable.Take(4))}");
    }
}
