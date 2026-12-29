using Serilog.Core;
using Serilog.Events;

namespace GhaylStack.Framework.Web.Observability.Logging.Serilog;

internal sealed class LogPrivacy : ILogEventEnricher
{
    private static readonly string[] SensitiveFields =
    [
        "password", "credential", "authorization", "secret", "connectionstring", "token", "cookie",
        "useragent", "user-agent", "user_agent", "username", "userid", "tenantid", "organizationid", "email", "requestpath", "querystring", "requesturi",
        "requesturl", "granturl", "grantkey", "clientip", "remoteip", "apikey"
    ];

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var property in logEvent.Properties.Where(static pair => Sensitive(pair.Key, pair.Value)))
        {
            logEvent.AddOrUpdateProperty(new LogEventProperty(property.Key, new ScalarValue("[redacted]")));
        }
    }

    // Literal messages and exception text cannot be rewritten by a Serilog enricher.
    internal static bool ContainsSensitiveText(LogEvent entry) =>
        UnsafeText(entry.MessageTemplate.Text) || (entry.Exception is { } exception && UnsafeText(exception.ToString()));

    private static bool Sensitive(string key, LogEventPropertyValue value)
    {
        if (key.Equals("Id", StringComparison.OrdinalIgnoreCase)
            || key.EndsWith("Id", StringComparison.Ordinal)
            || key.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
            || SensitiveFields.Any(field => key.Contains(field, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return value switch
        {
            ScalarValue { Value: string text } => UnsafeText(text),
            ScalarValue { Value: Uri or Guid } => true,
            StructureValue nested => nested.Properties.Any(static p => Sensitive(p.Name, p.Value)),
            SequenceValue sequence => sequence.Elements.Any(static item => Sensitive(string.Empty, item)),
            DictionaryValue map => map.Elements.Any(static pair => Sensitive(pair.Key.Value?.ToString() ?? "", pair.Value)),
            _ => false
        };
    }

    private static bool UnsafeText(string text) =>
        text.Contains("://", StringComparison.Ordinal)
        || text.Contains("/grants/", StringComparison.OrdinalIgnoreCase)
        || text.Contains("/grant/", StringComparison.OrdinalIgnoreCase)
        || text.Contains("password=", StringComparison.OrdinalIgnoreCase)
        || text.Contains("token=", StringComparison.OrdinalIgnoreCase)
        || text.Contains("bearer ", StringComparison.OrdinalIgnoreCase)
        || text.Contains("authorization:", StringComparison.OrdinalIgnoreCase);
}
