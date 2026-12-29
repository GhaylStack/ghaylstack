namespace GhaylStack.Framework.Eventing.Outbox;

internal static class DeliveryFailure
{
    internal const string UnknownEvent = "Cannot deserialize an unrecognized event.";
    internal const string InvalidPayload = "Event JSON is invalid.";
    internal const string InvalidIdentity = "Event metadata does not match its outbox entry.";
    internal const string Publish = "A consumer or transport failed during publication.";
    internal const string Timeout = "Publication timed out.";
    internal const string Read = "The event could not be read.";

    // A caller may supply an arbitrary exception message, including credentials.
    internal static string SafeReason(string reason) => reason switch
    {
        UnknownEvent or InvalidPayload or InvalidIdentity or Publish or Timeout or Read => reason,
        _ => "Delivery failed."
    };
}
