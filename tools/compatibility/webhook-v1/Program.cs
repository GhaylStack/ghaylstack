using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhaylStack.WebhookUpgrade;

internal enum ActionKind { Plan, Apply, Verify }

internal sealed record Operation(ActionKind Kind, bool Reverse, string Command)
{
    internal static Operation Parse(string[] args) => args switch
    {
        [] or ["plan"] => new(ActionKind.Plan, false, "plan"),
        ["apply"] => new(ActionKind.Apply, false, "apply"),
        ["verify"] => new(ActionKind.Verify, false, "verify"),
        ["plan-rollback"] => new(ActionKind.Plan, true, "plan-rollback"),
        ["rollback"] => new(ActionKind.Apply, true, "rollback"),
        ["verify-rollback"] => new(ActionKind.Verify, true, "verify-rollback"),
        _ => throw new InvalidDataException()
    };
}

internal sealed record Scope(
    string Database, string Role, int Port, string KeyRing,
    Dictionary<string, int> Tenants, string Confirmation)
{
    // Bound both the inventory and the work staged in memory under the writer lock.
    internal const int MaximumRows = 50_000;
    private const int MaximumInput = 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    internal static async Task<Scope> ReadAsync(Stream input, Operation operation, CancellationToken token)
    {
        byte[] bytes = new byte[MaximumInput + 1];
        int count = await input.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, token);
        if (count > MaximumInput)
            throw new InvalidDataException();

        var scope = JsonSerializer.Deserialize<Scope>(bytes.AsSpan(0, count), Options)
            ?? throw new InvalidDataException();
        if (!IsIdentifier(scope.Database) || !scope.Database.StartsWith("gs_snapshot_", StringComparison.Ordinal)
            || !IsIdentifier(scope.Role) || scope.Port is < 1 or > 65535
            || !Path.IsPathFullyQualified(scope.KeyRing)
            || scope.KeyRing.StartsWith(@"\\", StringComparison.Ordinal)
            || scope.KeyRing.StartsWith("//", StringComparison.Ordinal)
            || scope.Confirmation != $"isolated-nonproduction/{operation.Command}/{scope.Database}/{scope.Role}"
            || scope.Tenants.Count == 0
            || scope.Tenants.Any(x => string.IsNullOrWhiteSpace(x.Key)
                || x.Key.Length > 512 || x.Key.Trim() != x.Key || x.Key.Any(char.IsControl) || x.Value < 1)
            || scope.Tenants.Values.Sum(x => (long)x) > MaximumRows)
            throw new InvalidDataException();

        return scope;
    }

    private static bool IsIdentifier(string value) =>
        value.Length is >= 1 and <= 63 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');
}

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (!Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Provide an isolated snapshot request on redirected standard input.");
            return 1;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        ConsoleCancelEventHandler cancel = (_, e) => { e.Cancel = true; timeout.Cancel(); };
        Console.CancelKeyPress += cancel;
        try
        {
            return await RunAsync(args, Console.OpenStandardInput(),
                Environment.GetEnvironmentVariable("GS_WEBHOOK_SNAPSHOT_PASSWORD"), Console.Out, timeout.Token);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    internal static async Task<int> RunAsync(
        string[] args, Stream input, string? password, TextWriter output, CancellationToken token)
    {
        string stage = "request";
        try
        {
            var operation = Operation.Parse(args);
            var scope = await Scope.ReadAsync(input, operation, token);
            if (string.IsNullOrWhiteSpace(password))
                throw new InvalidDataException();

            stage = "key ring";
            token.ThrowIfCancellationRequested();
            using var ring = new ReadOnlyRing(scope.KeyRing);
            var transform = ring.For(operation.Reverse);
            var report = await Snapshot.ExecuteAsync(scope, password, operation, transform, s => stage = s, token);
            output.WriteLine($"{operation.Command} complete rows={report.Total} empty={report.Empty} " +
                $"already={report.Already} {(operation.Kind == ActionKind.Apply ? "changed" : "pending")}={report.Pending}");
            return 0;
        }
        catch (OperationCanceledException)
        {
            output.WriteLine("Operation cancelled. Verify snapshot state before retrying.");
            return 130;
        }
        catch (Exception)
        {
            // Driver and protector exceptions may contain server, key, path or data details.
            output.WriteLine($"Operation incomplete during {stage}. Verify snapshot state before retrying.");
            return 1;
        }
    }
}
