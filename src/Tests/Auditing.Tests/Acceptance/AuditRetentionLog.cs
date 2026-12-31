using Microsoft.Extensions.Logging;
using System.Globalization;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

// Never put the captured state, rendered message or forbidden values in assertion diagnostics.
internal sealed class AuditTestLog<T> : ILogger<T>
{
    private readonly List<Entry> entries = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var fields = (state as IEnumerable<KeyValuePair<string, object?>>)?.ToArray() ?? [];
        var hasException = exception is not null || state is Exception || fields.Any(field => field.Value is Exception);
        var rendered = formatter(state, exception);
        var values = fields.Select(field => Convert.ToString(field.Value, CultureInfo.InvariantCulture));
        entries.Add(new Entry(logLevel, rendered, string.Join('\n', values), hasException));
    }

    internal IEnumerable<Entry> At(LogLevel level) => entries.Where(entry => entry.Level == level);

    internal void AssertSafe(params string[] forbidden)
    {
        foreach (var entry in entries)
        {
            Assert.False(entry.HasException, "An exception object reached the logger.");
            Assert.False(forbidden.Any(entry.Contains), "A protected value reached the log message or structured state.");
        }
    }

    internal sealed class Entry(LogLevel level, string message, string state, bool hasException)
    {
        internal LogLevel Level { get; } = level;
        internal bool HasException { get; } = hasException;

        internal bool Contains(string value) =>
            message.Contains(value, StringComparison.Ordinal) || state.Contains(value, StringComparison.Ordinal);

        internal bool HasNumber(int expected)
        {
            var tokens = message.Split([' ', '#', ':', '.', ',', ';', '(', ')', '[', ']', '/', '='], StringSplitOptions.RemoveEmptyEntries);
            return tokens.Any(token => int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n == expected);
        }
    }
}
