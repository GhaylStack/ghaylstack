using GhaylStack.Framework.Core;
using GhaylStack.Framework.Core.Common;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using System.Net;

namespace Ghayl.ContractProbe;

internal sealed partial class Checks
{
    internal sealed record Result(string Id, bool Passed, string? Failure);
    private readonly List<Result> results = [];

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new ProbeFailure(description);
    }

    private sealed class ProbeFailure(string detail) : Exception(detail);

    private static T Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T exception) { return exception; }
        throw new ProbeFailure($"Expected {typeof(T).Name}");
    }

    private static async Task<T> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T exception) { return exception; }
        throw new ProbeFailure($"Expected {typeof(T).Name}");
    }

    private async Task CaseAsync(string id, Func<Task> body)
    {
        try
        {
            await body();
            results.Add(new(id, true, null));
        }
        catch (Exception ex)
        {
            var detail = ex is ProbeFailure ? ex.Message : ex.GetType().Name;
            results.Add(new(id, false, detail));
            Console.Error.WriteLine($"{id} failed: {detail}");
        }
    }

    private void Case(string id, Action body) =>
        CaseAsync(id, () => { body(); return Task.CompletedTask; }).GetAwaiter().GetResult();

    internal static async Task<IReadOnlyList<Result>> EvaluateAsync()
    {
        var suite = new Checks();
        suite.Core();
        suite.Modules();
        suite.Injection();
        await suite.DispatchAsync();
        return suite.results;
    }

    private sealed record Raised(Guid Key, DateTimeOffset At) : DomainEvent(Key, At, "trace", "org");
    private sealed class Account(int key) : AggregateRoot<int>
    {
        public void Publish(IDomainEvent item)
        {
            Id = key;
            AddDomainEvent(item);
        }
    }

    [StoredName("DurableAlias")]
    private class Renamable;
    private sealed class Child : Renamable;

    private void Core()
    {
        Case("06.events.identity-and-order", () =>
        {
            var owner = new Account(12);
            var neighbor = new Account(21);
            var reader = owner.DomainEvents;
            var first = DomainEvent.Create((id, at) => new Raised(id, at));
            var second = DomainEvent.Create((id, at) => new Raised(id, at));
            owner.Publish(first);
            owner.Publish(second);
            owner.Publish(first);
            neighbor.Publish(second);
            Check(owner.Id == 12 && neighbor.Id == 21, "entity identity");
            Check(reader.SequenceEqual([first, second, first]), "live ordered reader");
            owner.ClearDomainEvents();
            owner.ClearDomainEvents();
            Check(reader.Count == 0 && owner.Id == 12, "idempotent clear retains identity");
            Check(ReferenceEquals(neighbor.DomainEvents.Single(), second), "entity isolation");
        });
        Case("06.events.factory", () =>
        {
            var visited = 0;
            var start = DateTimeOffset.UtcNow;
            var created = DomainEvent.Create((id, at) =>
            {
                visited++;
                return new Raised(id, at);
            });
            var next = DomainEvent.Create((id, at) => new Raised(id, at));
            Check(visited == 1 && created.EventId != Guid.Empty && created.EventId != next.EventId, "unique event IDs");
            Check(created.OccurredOnUtc.Offset == TimeSpan.Zero
                  && created.OccurredOnUtc >= start && created.OccurredOnUtc <= DateTimeOffset.UtcNow, "UTC event clock");
            Check(created.TenantId == "org" && created.CorrelationId == "trace", "metadata");
            Check(created == new Raised(created.Key, created.At), "value equality");
            Throws<ArgumentNullException>(() => DomainEvent.Create<Raised>(null!));
            var thrown = new ArithmeticException();
            Check(ReferenceEquals(thrown, Throws<ArithmeticException>(
                () => DomainEvent.Create<Raised>((_, _) => throw thrown))), "factory exception identity");
        });
        Case("06.money.precision-and-copies", () =>
        {
            var one = new Money(1.2345m, "omr");
            var pair = new Money(-1.2345m, "OMR");
            Check((one + pair) == Money.Zero() && one.Currency == "OMR", "scale and equality");
            Check(one.Round(3).Amount == 1.235m && pair.Round(3).Amount == -1.235m, "ties away from zero");
            Check(Money.FractionDigits("OmR") == 3 && Money.FractionDigits("JPY") == 2, "currency policy");
            Check((one - pair) == one * 2m && one.Amount == 1.2345m && one with { Amount = 0m } == Money.Zero(),
                "operators and immutable copies");
        });
        Case("06.money.invalid-operands", () =>
        {
            Throws<ArgumentException>(() => new Money(1m, "  "));
            Throws<ArgumentException>(() => Money.Zero(null!));
            Throws<InvalidOperationException>(() => Money.Zero().Subtract(Money.Zero("USD")));
            Throws<InvalidOperationException>(() => Money.Zero().Add(Money.Zero("EUR")));
            Throws<ArgumentNullException>(() => Money.Zero().Add(null!));
            Throws<ArgumentNullException>(() => _ = (Money)null! * 1m);
            Throws<OverflowException>(() => new Money(decimal.MaxValue, "omr").Multiply(2m));
        });
        Case("06.errors.status-and-logs", () =>
        {
            var cause = new InvalidOperationException("inner");
            var reasons = new List<string> { "one", "two" };
            var error = new CustomException("fallback", cause, reasons, HttpStatusCode.Conflict);
            reasons.Clear();
            Check(ReferenceEquals(error.InnerException, cause)
                  && error.StatusCode == HttpStatusCode.Conflict && error.ErrorMessages.SequenceEqual(["one", "two"]),
                  "error details snapshot");
            Check(new CustomException().StatusCode == HttpStatusCode.InternalServerError
                  && new CustomException().Message == "An error occurred."
                  && new CustomException("value", (IEnumerable<string>?)null).ErrorMessages.Count == 0, "500 defaults");
            Check(new ForbiddenException() is { MessageKey: "Error.ForbiddenAccess", StatusCode: HttpStatusCode.Forbidden }
                  && new UnauthorizedException() is { MessageKey: "Error.AuthenticationFailed", StatusCode: HttpStatusCode.Unauthorized }
                  && new NotFoundException() is { MessageKey: null, StatusCode: HttpStatusCode.NotFound }, "client defaults");
            Check(new ForbiddenException("fallback").MessageKey is null, "literal fallback");
        });
        Case("06.errors.catalog-transition", () =>
        {
            var issue = new NotFoundException("English fallback");
            Check(ReferenceEquals(issue, issue.Localized<Checks>("module.key", 4, "b"))
                  && issue.ResourceSource == typeof(Checks)
                  && issue.MessageArgs.SequenceEqual([4, "b"]), "typed catalog");
            Throws<ArgumentException>(() => issue.Localized("  "));
            Throws<ArgumentNullException>(() => issue.Localized<Checks>("next", null!));
            Check(issue.MessageKey == "module.key", "reject partial update");
            issue.Localized("shared.key");
            Check(issue.ResourceSource == null && issue.MessageArgs.Count == 0 && issue.Message == "English fallback"
                  && issue.StatusCode == HttpStatusCode.NotFound, "shared catalog resets marker only");
            Check(typeof(KeyNotFoundException).IsAssignableFrom(typeof(LocalizedKeyNotFoundException))
                  && typeof(UnauthorizedAccessException).IsAssignableFrom(typeof(LocalizedUnauthorizedAccessException)),
                "audit exception families");
        });
        Case("06.persistence.names", () =>
        {
            Check(StoredNameAttribute.For(typeof(Renamable)) == "DurableAlias", "persisted alias");
            Check(StoredNameAttribute.For(typeof(Child)) == "Child", "alias cannot leak to subclass");
            Throws<ArgumentNullException>(() => StoredNameAttribute.For(null!));
        });
        Case("06.persistence.redis-prefixes", () =>
        {
            foreach (var empty in new string?[] { null, string.Empty, "::" })
                Check(RedisKeyPrefix.Normalize(empty) == "", "unprefixed layout");
            foreach (var prefix in new[] { "Team:Om", "Team:Om:", "Team:Om:::" })
                Check(RedisKeyPrefix.Normalize(prefix) == "Team:Om:", "preserve namespace");
            foreach (var invalid in new[] { "{slot", "slot}", "a b", "a\t", "a\0b", "a\u00a0b", "\u2028" })
                Check(Throws<InvalidOperationException>(() => RedisKeyPrefix.Normalize(invalid)).Message
                    .Contains(RedisKeyPrefix.ConfigurationKey, StringComparison.Ordinal), "configuration error locality");
        });
        Case("06.localization.compatibility", () =>
        {
            Check(SupportedCultures.Default == "en-US" && SupportedCultures.Tags.SetEquals(["en-US", "ar-OM", "pt-BR"]),
                "persisted locale set");
            Check(!SupportedCultures.Tags.Contains("ar-om") && !SupportedCultures.Tags.Contains("ar"),
                "specific ordinal tags");
        });
    }
}
