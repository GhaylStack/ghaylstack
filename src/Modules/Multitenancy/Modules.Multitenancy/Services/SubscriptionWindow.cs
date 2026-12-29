namespace GhaylStack.Modules.Multitenancy.Services;

/// <summary>
/// One UTC observation drives both enforcement and the value shown to the user.
/// The validity instant and the last instant of grace are inclusive.
/// </summary>
internal readonly record struct SubscriptionWindow(DateTime Now, DateTime ValidUpto, DateTime GraceEndsUtc)
{
    public const string Active = nameof(Active);
    public const string InGrace = nameof(InGrace);
    public const string Expired = nameof(Expired);

    public string State
    {
        get
        {
            if (Now <= ValidUpto)
            {
                return Active;
            }

            return Now <= GraceEndsUtc ? InGrace : Expired;
        }
    }

    public int DaysUntilExpiry => DaysUntil(ValidUpto);
    public int GraceDaysLeft => DaysUntil(GraceEndsUtc);

    public static SubscriptionWindow Observe(DateTime now, DateTime validity, int graceDays)
    {
        var end = DateTime.SpecifyKind(validity, DateTimeKind.Utc);
        var daysAvailable = (DateTime.MaxValue - end).Days;
        var boundary = graceDays > daysAvailable
            ? DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc)
            : end.AddDays(Math.Max(0, graceDays));
        return new SubscriptionWindow(now, end, boundary);
    }

    public (DateTime Start, DateTime End) Renew(int months)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(months);
        var start = Now > ValidUpto ? Now : ValidUpto;
        return (start, start.AddMonths(months));
    }

    private int DaysUntil(DateTime date)
    {
        var ticks = date.Ticks - Now.Ticks;
        return ticks <= 0 ? 0 : 1 + (int)((ticks - 1) / TimeSpan.TicksPerDay);
    }
}
