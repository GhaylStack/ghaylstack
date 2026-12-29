using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Auditing.Contracts;
using ActivityKind = GhaylStack.Modules.Auditing.Contracts.ActivityKind;

namespace GhaylStack.Modules.Auditing;

public static partial class Audit
{
    private sealed record Configuration(IAuditPublisher Target, IAuditSerializer Format, IAuditEnricher[] Enrichers);

    private static readonly Lock ConfigureLock = new();
    private static Configuration _settings = new(new UnconfiguredPublisher(), new SystemTextJsonAuditSerializer(), []);

    internal static IAuditScope EmptyScope { get; } =
        new DefaultAuditScope(null, null, null, null, null, null, null, null, AuditTag.None);

    public static IAuditPublisher Publisher => Volatile.Read(ref _settings).Target;
    public static IAuditSerializer Serializer => Volatile.Read(ref _settings).Format;

    public static void Configure(
        IAuditPublisher publisher, IAuditSerializer? serializer = null, IEnumerable<IAuditEnricher>? enrichers = null)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        var ordered = enrichers?.ToArray() ?? [];
        lock (ConfigureLock)
        {
            Volatile.Write(ref _settings, new Configuration(publisher, serializer ?? _settings.Format, ordered));
        }
    }

    public static Builder ForEntityChange(
        string dbContext, string? schema, string table, string entityName, string key,
        EntityOperation operation, IEnumerable<PropertyChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var snapshot = changes.Select(SnapshotChange).ToArray();
        var payload = new EntityChangeEventPayload(dbContext, schema, table, entityName, key, operation, snapshot, null);
        return new Builder(AuditEventType.EntityChange, AuditSeverity.Information, payload);
    }

    private static PropertyChange SnapshotChange(PropertyChange change)
    {
        if (!change.IsSensitive)
        {
            return change;
        }

        return change with
        {
            OldValue = change.OldValue is null ? null : Mask,
            NewValue = change.NewValue is null ? null : Mask
        };
    }

    public static Builder ForActivity(ActivityKind kind, string name) =>
        new(AuditEventType.Activity, AuditSeverity.Information,
            new ActivityEventPayload(kind, name, null, 0, BodyCapture.None, 0, 0, null, null));

    public static Builder ForSecurity(SecurityAction action)
    {
        var severity = action is SecurityAction.LoginFailed or SecurityAction.PermissionDenied or SecurityAction.PolicyFailed
            ? AuditSeverity.Warning
            : AuditSeverity.Information;
        return new Builder(AuditEventType.Security, severity, new SecurityEventPayload(action, null, null, null, null, null));
    }

    public static Builder ForException(
        Exception ex, ExceptionArea area = ExceptionArea.None, string? routeOrLocation = null, AuditSeverity? severity = null)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var type = ex.GetType();
        if (ex is ILocalizableMessage and not CustomException && type.BaseType is { } underlying)
        {
            type = underlying;
        }

        var frames = new StackTrace(ex, fNeedFileInfo: true).GetFrames().Take(20).Select(DescribeFrame).ToArray();
        var details = new ExceptionEventPayload(area, type.FullName ?? type.Name,
            SafeText(ex.Message), frames, ReadData(ex.Data), routeOrLocation);
        return new Builder(AuditEventType.Exception, severity ?? ExceptionSeverityClassifier.Classify(ex), details);
    }

    private const string Mask = "****";

    [GeneratedRegex(@"password|passwd|secret|authorization|connection.?string|api.?key|token|auth.?code|\botp\b|\bpin\b|bearer|cookie|e.?mail|phone|national.?id",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SensitiveName();

    [GeneratedRegex(@"(?:password|passwd|secret|authorization|connection.?string|api.?key|token|auth.?code|otp|pin|cookie)\s*[""']?\s*[:=]|(?:bearer|basic)\s+\S+|\S+@\S+\.\S+|://[^/\s]+:[^/\s]+@|\beyJ[\w-]+\.[\w-]+\.[\w-]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex SensitiveText();

    private static string SafeText(string value) => SensitiveText().IsMatch(value) ? Mask : value;

    private static object? ClaimValue(string name, object? value)
    {
        if (value is not null && SensitiveName().IsMatch(name))
        {
            return Mask;
        }

        return value is string text ? SafeText(text) : value;
    }

    private static Dictionary<string, object?>? ReadData(IDictionary data)
    {
        if (data.Count == 0)
        {
            return null;
        }

        var fields = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in data)
        {
            string? key = Convert.ToString(entry.Key, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(key))
            {
                continue;
            }

            fields[SafeText(key)] = SensitiveName().IsMatch(key) ? Mask : entry.Value switch
            {
                null => null,
                string text => SafeText(text),
                Guid or DateTime or DateTimeOffset or TimeSpan or decimal => entry.Value,
                object scalar when scalar.GetType().IsPrimitive => scalar,
                _ => Mask
            };
        }

        return fields;
    }

    private static string DescribeFrame(StackFrame frame)
    {
        var method = frame.GetMethod();
        string qualified = $"{method?.DeclaringType?.FullName}.{method?.Name}";
        var file = Path.GetFileName(frame.GetFileName()?.Replace('\\', '/'));
        return string.IsNullOrEmpty(file) ? qualified
            : string.Create(CultureInfo.InvariantCulture, $"{qualified} ({file}:{frame.GetFileLineNumber()})");
    }

    private sealed class UnconfiguredPublisher : IAuditPublisher
    {
        public IAuditScope CurrentScope => EmptyScope;
        public ValueTask PublishAsync(IAuditEvent auditEvent, CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1724", Justification = "Audit.Builder is a published nested type used by application modules.")]
    public sealed class Builder
    {
        private readonly AuditEventType _eventType;
        private DateTime _occurred = DateTime.UtcNow;
        private string? _tenant;
        private string? _user;
        private string? _name;
        private string? _trace = Activity.Current?.TraceId.ToString();
        private string? _span = Activity.Current?.SpanId.ToString();
        private string? _correlation;
        private string? _request;
        private string? _source;
        private AuditTag _tags;
        private AuditSeverity _severity;
        private object _payload;

        internal Builder(AuditEventType eventType, AuditSeverity severity, object payload)
        {
            _eventType = eventType;
            _severity = severity;
            _payload = payload;
        }

        public Builder At(DateTime utc)
        {
            _occurred = utc.Kind == DateTimeKind.Utc ? utc : utc.ToUniversalTime();
            return this;
        }

        public Builder WithTenant(string? tenantId)
        {
            _tenant = tenantId;
            return this;
        }

        public Builder WithUser(string? userId, string? userName = null)
        {
            _user = userId;
            _name = userName;
            return this;
        }

        public Builder WithTrace(string? traceId, string? spanId = null)
        {
            _trace = traceId;
            _span = spanId;
            return this;
        }

        public Builder WithCorrelation(string? correlationId)
        {
            _correlation = correlationId;
            return this;
        }

        public Builder WithRequestId(string? requestId)
        {
            _request = requestId;
            return this;
        }

        public Builder WithSource(string? source)
        {
            _source = source;
            return this;
        }

        public Builder WithSeverity(AuditSeverity severity)
        {
            _severity = severity;
            return this;
        }

        public Builder WithTags(AuditTag tags)
        {
            _tags |= tags;
            return this;
        }

        public Builder WithEntityTransactionId(string? transactionId)
        {
            if (_payload is EntityChangeEventPayload entity)
            {
                _payload = entity with { TransactionId = transactionId };
            }

            return this;
        }

        public Builder WithSecurityContext(
            string? subjectId = null, string? clientId = null, string? authMethod = null,
            string? reasonCode = null, IReadOnlyDictionary<string, object?>? claims = null)
        {
            if (_payload is SecurityEventPayload security)
            {
                _payload = security with
                {
                    SubjectId = subjectId,
                    ClientId = clientId,
                    AuthMethod = authMethod,
                    ReasonCode = reasonCode is null ? null : SafeText(reasonCode),
                    ClaimsSnapshot = claims?.ToDictionary(pair => pair.Key,
                        pair => ClaimValue(pair.Key, pair.Value), StringComparer.Ordinal)
                };
            }

            return this;
        }

        public Builder WithActivityResult(
            int? statusCode, int durationMs, BodyCapture captured = BodyCapture.None, int requestSize = 0,
            int responseSize = 0, object? requestPreview = null, object? responsePreview = null)
        {
            if (_payload is ActivityEventPayload activity)
            {
                _payload = activity with
                {
                    StatusCode = statusCode,
                    DurationMs = durationMs,
                    Captured = captured,
                    RequestSize = requestSize,
                    ResponseSize = responseSize,
                    RequestPreview = requestPreview,
                    ResponsePreview = responsePreview
                };
            }

            return this;
        }

        public ValueTask WriteAsync(CancellationToken ct = default)
        {
            // Pair the ordered enrichers and the publisher from a single configuration.
            var selected = Volatile.Read(ref _settings);
            var envelope = new AuditEnvelope(Guid.CreateVersion7(), _occurred, DateTime.UtcNow,
                _eventType, _severity, _tenant, _user, _name, _trace, _span, _correlation, _request, _source, _tags, _payload);
            foreach (var enricher in selected.Enrichers)
            {
                enricher.Enrich(envelope);
            }

            return selected.Target.PublishAsync(envelope, ct);
        }
    }
}
