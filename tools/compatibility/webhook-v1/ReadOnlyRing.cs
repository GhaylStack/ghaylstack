using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GhaylStack.WebhookUpgrade;

internal sealed class ReadOnlyRing : IDisposable
{
    private const string Previous = "FSH.Webhooks.SubscriptionSecret.v1";
    private const string Current = "GhaylStack.Webhooks.SubscriptionSecret.v2";

    private readonly ServiceProvider services;

    internal ReadOnlyRing(string path)
    {
        var directory = new DirectoryInfo(path);
        if (!directory.Exists || directory.LinkTarget != null ||
            directory.EnumerateFiles("*.xml").Any(f => f.LinkTarget != null))
            throw new InvalidDataException();

        // Freeze the full trusted snapshot, including revocations, for this operation.
        var elements = new FileSystemXmlRepository(directory, NullLoggerFactory.Instance).GetAllElements();
        if (elements.Any(x => (x.Name != "key" && x.Name != "revocation")
            || x.Descendants().Any(e => e.Name.LocalName == "encryptedSecret")))
            throw new InvalidDataException();

        var collection = new ServiceCollection();
        collection.AddDataProtection().SetApplicationName("GhaylStack").DisableAutomaticKeyGeneration();
        collection.Configure<KeyManagementOptions>(options => options.XmlRepository = new FrozenRepository(elements));
        services = collection.BuildServiceProvider();
    }

    internal Transform For(bool reverse)
    {
        var now = DateTimeOffset.UtcNow;
        var keys = services.GetRequiredService<IKeyManager>().GetAllKeys();
        if (!keys.Any(k => !k.IsRevoked && k.ActivationDate <= now && now < k.ExpirationDate))
            throw new InvalidDataException();

        var provider = services.GetRequiredService<IDataProtectionProvider>();
        var previous = provider.CreateProtector(Previous);
        var current = provider.CreateProtector(Current);
        return reverse ? new(current, previous) : new(previous, current);
    }

    public void Dispose() => services.Dispose();

    private sealed class FrozenRepository(IReadOnlyCollection<XElement> elements) : IXmlRepository
    {
        public IReadOnlyCollection<XElement> GetAllElements() => elements;
        public void StoreElement(XElement element, string friendlyName) => throw new NotSupportedException();
    }
}

internal sealed class Transform(IDataProtector source, IDataProtector target)
{
    internal const int MaximumLength = 512;

    internal string? Convert(string? existing)
    {
        if (string.IsNullOrEmpty(existing))
            return existing;
        if (existing.Length > MaximumLength)
            throw new InvalidDataException();

        byte[] payload = WebEncoders.Base64UrlDecode(existing);
        if (WebEncoders.Base64UrlEncode(payload) != existing)
            throw new InvalidDataException();

        try
        {
            // Idempotency requires positive authentication under the requested destination.
            CryptographicOperations.ZeroMemory(target.Unprotect(payload));
            return existing;
        }
        catch (CryptographicException)
        {
            // Only an authenticated source payload can be converted.
            byte[] clear = source.Unprotect(payload);
            try
            {
                byte[] replacement = target.Protect(clear);
                string encoded = WebEncoders.Base64UrlEncode(replacement);
                if (encoded.Length > MaximumLength)
                    throw new InvalidDataException();

                byte[] roundTrip = target.Unprotect(replacement);
                try
                {
                    if (!CryptographicOperations.FixedTimeEquals(clear, roundTrip))
                        throw new InvalidDataException();
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(roundTrip);
                }
                return encoded;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
    }
}
