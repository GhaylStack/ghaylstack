using System;

namespace GhaylStack.Framework.Web.Idempotency;

public sealed class IdempotencyOptions
{
    public string HeaderName { get; set; } = "Idempotency-Key";
    public TimeSpan DefaultTtl { get; set; } = TimeSpan.FromHours(24);
    public TimeSpan ReservationTtl { get; set; } = TimeSpan.FromMinutes(1);
    public int MaxKeyLength { get; set; } = 128;
}
