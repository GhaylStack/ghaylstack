namespace GhaylStack.Modules.Billing.Features.v1;

// Both invoice and wallet searches require the query values, then normalize them for the handler.
internal static class BillingPage
{
    internal static int Number(int value) => value > 0 ? value : 1;

    internal static int Size(int value) => value > 0 ? Math.Min(value, 100) : 20;
}
