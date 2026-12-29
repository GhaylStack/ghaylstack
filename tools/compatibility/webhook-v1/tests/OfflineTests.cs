using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Xunit;

namespace GhaylStack.WebhookUpgrade.Tests;

public sealed class OfflineTests
{
    private static Scope Request(string path, string command = "plan") => new(
        "gs_snapshot_synthetic", "operator_test", 5432, path, new() { ["Acme"] = 2, ["Globex"] = 2 },
        $"isolated-nonproduction/{command}/gs_snapshot_synthetic/operator_test");

    private static MemoryStream Input(Scope scope) => new(JsonSerializer.SerializeToUtf8Bytes(scope));

    [Fact]
    public void Mixed_forward_and_reverse_are_idempotent_including_new_inserts()
    {
        using var keys = new SyntheticRing();
        var before = keys.Capture();
        using var ring = new ReadOnlyRing(keys.Path);
        var scope = Request(keys.Path);
        var sample = SyntheticRing.Sample();
        var second = SyntheticRing.Sample();
        List<Subscription> rows =
        [
            new(Guid.NewGuid(), "Acme", keys.Previous.Protect(sample)),
            new(Guid.NewGuid(), "Globex", keys.Current.Protect(second)),
            new(Guid.NewGuid(), "Acme", null),
            new(Guid.NewGuid(), "Globex", string.Empty)
        ];
        var forward = Plan.Build(rows, scope, ring.For(false), TestContext.Current.CancellationToken);
        Assert.Equal((4, 2, 1, 1), (forward.Total, forward.Empty, forward.Already, forward.Pending));
        Assert.True(keys.Current.Unprotect(forward.Expected[0].Secret!) == sample);
        Assert.True(rows.Skip(1).SequenceEqual(forward.Expected.Skip(1)));
        var repeated = Plan.Build(forward.Expected, scope, ring.For(false), TestContext.Current.CancellationToken);
        Assert.Equal(0, repeated.Pending);
        Assert.True(forward.Expected.SequenceEqual(repeated.Expected));

        string third = SyntheticRing.Sample();
        repeated.Expected.Add(new(Guid.NewGuid(), "Acme", keys.Current.Protect(third)));
        scope.Tenants["Acme"]++;
        var reverse = Plan.Build(repeated.Expected, scope, ring.For(true), TestContext.Current.CancellationToken);
        Assert.Equal(3, reverse.Pending);
        Assert.True(keys.Previous.Unprotect(reverse.Expected[0].Secret!) == sample);
        Assert.True(keys.Previous.Unprotect(reverse.Expected[1].Secret!) == second);
        Assert.True(keys.Previous.Unprotect(reverse.Expected[4].Secret!) == third);
        var again = Plan.Build(reverse.Expected, scope, ring.For(true), TestContext.Current.CancellationToken);
        Assert.Equal(0, again.Pending);
        Assert.True(reverse.Expected.SequenceEqual(again.Expected));
        Assert.True(keys.Unchanged(before));
    }

    [Fact]
    public void Tamper_wrong_ring_wrong_purpose_plaintext_and_oversize_are_refused()
    {
        using var keys = new SyntheticRing();
        using var foreign = new SyntheticRing();
        using var ring = new ReadOnlyRing(keys.Path);
        var transform = ring.For(false);
        var sample = SyntheticRing.Sample();
        string original = keys.Previous.Protect(sample);
        string overlength = keys.Previous.Protect(new string('x', Transform.MaximumLength));
        Assert.True(overlength.Length > Transform.MaximumLength);
        Assert.Throws<InvalidDataException>(() => transform.Convert(overlength));
        Assert.ThrowsAny<CryptographicException>(() => transform.Convert(SyntheticRing.Tamper(original)));
        Assert.ThrowsAny<CryptographicException>(() => transform.Convert(foreign.Previous.Protect(sample)));
        Assert.ThrowsAny<CryptographicException>(() => transform.Convert(keys.Current.CreateProtector("other").Protect(sample)));
        Assert.Throws<FormatException>(() => transform.Convert("unprotected!"));
        Assert.ThrowsAny<CryptographicException>(() => transform.Convert("YWJjZA"));
    }

    [Fact]
    public void Larger_authenticated_destination_is_refused_before_write()
    {
        using var keys = new SyntheticRing(useGcm: true);
        var sample = new string('a', 310);
        var original = keys.Previous.Protect(sample);
        Assert.True(original.Length <= Transform.MaximumLength);
        keys.AddCbcKey();
        var before = keys.Capture();
        using var ring = new ReadOnlyRing(keys.Path);
        Assert.Throws<InvalidDataException>(() => ring.For(false).Convert(original));
        Assert.True(keys.Unchanged(before));
    }

    [Fact]
    public void Missing_empty_and_revoked_rings_are_never_repaired()
    {
        using var keys = new SyntheticRing();
        var missing = Path.Combine(keys.Path, "missing");
        Assert.Throws<InvalidDataException>(() => new ReadOnlyRing(missing));
        Assert.False(Directory.Exists(missing));
        keys.RevokeAll();
        var before = keys.Capture();
        using var revoked = new ReadOnlyRing(keys.Path);
        Assert.Throws<InvalidDataException>(() => revoked.For(false));
        Assert.True(keys.Unchanged(before));

        Directory.CreateDirectory(missing);
        try
        {
            using var empty = new ReadOnlyRing(missing);
            Assert.Throws<InvalidDataException>(() => empty.For(false));
            Assert.Empty(Directory.EnumerateFiles(missing));
        }
        finally
        {
            Directory.Delete(missing);
        }
    }

    [Fact]
    public void Missing_extra_case_folded_or_duplicate_scope_and_cancellation_fail_closed()
    {
        using var keys = new SyntheticRing();
        using var ring = new ReadOnlyRing(keys.Path);
        var transform = ring.For(false);
        var scope = Request(keys.Path);
        var token = TestContext.Current.CancellationToken;
        Subscription first = new(Guid.NewGuid(), "Acme", null);
        Subscription second = new(Guid.NewGuid(), "Globex", null);
        Subscription third = new(Guid.NewGuid(), "Globex", null);
        Assert.Throws<InvalidDataException>(() => Plan.Build([first, second, third], scope, transform, token));
        Assert.Throws<InvalidDataException>(() => Plan.Build([first, first, second, third], scope, transform, token));
        Assert.Throws<InvalidDataException>(() => Plan.Build([new(Guid.NewGuid(), "Other", null)], scope, transform, token));
        Assert.Throws<InvalidDataException>(() => Plan.Build([new(Guid.NewGuid(), "acme", null)], scope, transform, token));
        Assert.Throws<InvalidDataException>(() => Plan.Build([new(Guid.Empty, "Acme", null)], scope, transform, token));
        Assert.Throws<OperationCanceledException>(() => Plan.Build([first], scope, transform, new(true)));
    }

    [Fact]
    public async Task No_arguments_means_plan_and_each_mode_needs_separate_authorization()
    {
        using var keys = new SyntheticRing();
        var token = TestContext.Current.CancellationToken;
        Assert.Equal(ActionKind.Plan, Operation.Parse([]).Kind);
        foreach (var command in new[] { "plan", "apply", "verify", "plan-rollback", "rollback", "verify-rollback" })
        {
            var operation = Operation.Parse([command]);
            var request = Request(keys.Path, command);
            await Scope.ReadAsync(Input(request), operation, token);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                Scope.ReadAsync(Input(request with { Confirmation = "unconfirmed" }), operation, token));
        }
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            Scope.ReadAsync(Input(Request(keys.Path)), Operation.Parse(["apply"]), token));
        Assert.Throws<InvalidDataException>(() => Operation.Parse(["apply", "injected"]));
    }

    [Fact]
    public async Task Malformed_or_ambiguous_requests_fail_with_no_sensitive_diagnostics()
    {
        using var keys = new SyntheticRing();
        var request = Request(keys.Path);
        string marker = SyntheticRing.Sample();
        var token = TestContext.Current.CancellationToken;
        string valid = JsonSerializer.Serialize(request);
        foreach (string bad in new[]
        {
            valid.Replace("\"Acme\":2", "\"Acme\":1,\"Acme\":2", StringComparison.Ordinal),
            valid.Replace("\"Role\":", "\"Role\":\"other\",\"Role\":", StringComparison.Ordinal),
            valid.Insert(1, "\"extra\":1,"),
            JsonSerializer.Serialize(request with { Database = "postgres", Confirmation = "isolated-nonproduction/plan/postgres/operator_test" }),
            JsonSerializer.Serialize(request with { KeyRing = "relative-path" }),
            JsonSerializer.Serialize(request with { Port = 0 }),
            JsonSerializer.Serialize(request with { Tenants = [] }),
            JsonSerializer.Serialize(request with { Tenants = new() { ["Acme"] = 0 } }),
            JsonSerializer.Serialize(request with { Tenants = new() { ["Acme"] = Scope.MaximumRows + 1 } }),
            JsonSerializer.Serialize(request with { Tenants = new() { [" Acme"] = 1 } })
        })
        {
            using var input = new MemoryStream(Encoding.UTF8.GetBytes(bad));
            var error = await Record.ExceptionAsync(() => Scope.ReadAsync(input, Operation.Parse([]), token));
            Assert.True(error is InvalidDataException or JsonException);
        }
        using var result = new StringWriter();
        Assert.Equal(1, await Program.RunAsync([], Input(request), null, result, token));
        Assert.Equal(1, await Program.RunAsync([marker], Input(request), marker, result, token));
        Assert.Equal(130, await Program.RunAsync([], Input(request), marker, result, new(true)));
        Assert.False(result.ToString().Contains(marker, StringComparison.Ordinal));
    }
}
