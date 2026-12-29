using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.WebhookUpgrade.Tests;

internal sealed class SyntheticRing : IDisposable
{
    private readonly ServiceProvider services;
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gs-webhook-");

    internal string Path => directory.FullName;
    internal IDataProtector Previous { get; }
    internal IDataProtector Current { get; }

    internal SyntheticRing(bool useGcm = false)
    {
        services = Build(useGcm ? EncryptionAlgorithm.AES_256_GCM : EncryptionAlgorithm.AES_256_CBC);
        var now = DateTimeOffset.UtcNow;
        services.GetRequiredService<IKeyManager>().CreateNewKey(now.AddDays(-1), now.AddDays(7));
        var provider = services.GetRequiredService<IDataProtectionProvider>();
        Previous = provider.CreateProtector("FSH.Webhooks.SubscriptionSecret.v1");
        Current = provider.CreateProtector("GhaylStack.Webhooks.SubscriptionSecret.v2");
    }

    private ServiceProvider Build(EncryptionAlgorithm algorithm)
    {
        var collection = new ServiceCollection();
        collection.AddDataProtection().SetApplicationName("GhaylStack")
            .UseCryptographicAlgorithms(new AuthenticatedEncryptorConfiguration { EncryptionAlgorithm = algorithm })
            .PersistKeysToFileSystem(directory).DisableAutomaticKeyGeneration();
        return collection.BuildServiceProvider();
    }

    internal void AddCbcKey()
    {
        using var secondary = Build(EncryptionAlgorithm.AES_256_CBC);
        var now = DateTimeOffset.UtcNow;
        secondary.GetRequiredService<IKeyManager>().CreateNewKey(now.AddMinutes(-1), now.AddDays(7));
    }

    internal void RevokeAll() =>
        services.GetRequiredService<IKeyManager>().RevokeAllKeys(DateTimeOffset.UtcNow.AddMinutes(1));

    internal static string Sample() => Guid.NewGuid().ToString("N") + " / قيمة اصطناعية";

    internal static string Tamper(string value) =>
        value[..^4] + (value[^4] == 'X' ? "Y" : "X") + value[^3..];

    internal Dictionary<string, (DateTime Timestamp, byte[] Contents)> Capture() =>
        directory.EnumerateFiles().ToDictionary(f => f.Name, f => (f.LastWriteTimeUtc, File.ReadAllBytes(f.FullName)));

    internal bool Unchanged(Dictionary<string, (DateTime Timestamp, byte[] Contents)> before)
    {
        var after = Capture();
        return before.Count == after.Count && before.All(pair =>
            after.TryGetValue(pair.Key, out var file) && file.Timestamp == pair.Value.Timestamp
            && file.Contents.AsSpan().SequenceEqual(pair.Value.Contents));
    }

    public void Dispose()
    {
        services.Dispose();
        foreach (var file in directory.EnumerateFiles("*.xml"))
            file.Delete();
        directory.Delete();
    }
}
