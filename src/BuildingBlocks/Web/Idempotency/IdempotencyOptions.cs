using System;

namespace GhaylStack.Framework.Web.Idempotency;

public sealed class IdempotencyOptions
{
    // The endpoint filter can also construct this policy without a configuration provider.
    public IdempotencyOptions()
    {
        HeaderName = "Idempotency-Key";
        MaxKeyLength = 128;

        DefaultTtl = TimeSpan.FromHours(24);
        ReservationTtl = TimeSpan.FromMinutes(1);
    }

    public string HeaderName { get; set; }
    public TimeSpan DefaultTtl { get; set; }
    public TimeSpan ReservationTtl { get; set; }
    public int MaxKeyLength { get; set; }
}
