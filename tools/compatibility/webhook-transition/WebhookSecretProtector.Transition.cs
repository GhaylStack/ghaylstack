#if !GHAYL_WEBHOOK_TRANSITION
#error Import WebhookTransition.targets in the isolated operator project.
#endif

using System.Reflection;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

[assembly: AssemblyMetadata("GhaylStack.WebhookTransition", "read-both-write-v1")]

namespace GhaylStack.Modules.Webhooks.Services;

public sealed partial class WebhookSecretProtector
{
    private static TransitionProtector SelectFormat(IDataProtectionProvider provider, IDataProtector selected)
    {
        var original = provider.CreateProtector("FSH.Webhooks.SubscriptionSecret.v1");
        return new TransitionProtector(original, selected);
    }

    private sealed class TransitionProtector(IDataProtector original, IDataProtector current) : IDataProtector
    {
        // A peer with only the original reader must be able to consume every new write.
        public byte[] Protect(byte[] plaintext) => original.Protect(plaintext);

        public byte[] Unprotect(byte[] protectedData)
        {
            try
            {
                return original.Unprotect(protectedData);
            }
            catch (CryptographicException)
            {
                return current.Unprotect(protectedData);
            }
        }

        public IDataProtector CreateProtector(string purpose) =>
            new TransitionProtector(original.CreateProtector(purpose), current.CreateProtector(purpose));
    }
}
