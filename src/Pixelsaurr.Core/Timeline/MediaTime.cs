namespace Pixelsaurr.Core.Timeline;

/// <summary>
/// A point or span of time as an exact integer count of ticks. 705 600 000 ticks per second is divisible by every
/// common frame rate (24, 25, 30, 48, 50, 60 and their 1000/1001 variants) and by 44.1 and 48 kHz sample rates,
/// so frame and sample boundaries are whole ticks. Seconds as <see cref="double"/> never appear in the model.
/// </summary>
public readonly record struct MediaTime(long Ticks) : IComparable<MediaTime>
{
    public const long TicksPerSecond = 705_600_000;

    public static MediaTime Zero => default;

    public static MediaTime MaxValue => new(long.MaxValue);

    public double TotalSeconds => (double)Ticks / TicksPerSecond;

    /// <summary>Converts a rounded value from outside the model (UI, probing). Not for edit arithmetic.</summary>
    public MediaTime Scaled(double factor) => new((long)Math.Round(Ticks * factor));

    public static MediaTime FromSeconds(double seconds) => new((long)Math.Round(seconds * TicksPerSecond));

    /// <summary>Converts <paramref name="value"/> units of <c>numerator/denominator</c> seconds (a stream time base) to ticks, rounding to nearest.</summary>
    public static MediaTime FromRational(long value, long numerator, long denominator)
    {
        var scaled = (Int128)value * numerator * TicksPerSecond;
        return new(RoundDiv(scaled, denominator));
    }

    /// <summary>The inverse of <see cref="FromRational"/>: how many <c>numerator/denominator</c>-second units fit, rounded to nearest.</summary>
    public long ToRational(long numerator, long denominator)
    {
        var scaled = (Int128)Ticks * denominator;
        return RoundDiv(scaled, (Int128)numerator * TicksPerSecond);
    }

    public int CompareTo(MediaTime other) => Ticks.CompareTo(other.Ticks);

    public static MediaTime Min(MediaTime a, MediaTime b) => a <= b ? a : b;

    public static MediaTime Max(MediaTime a, MediaTime b) => a >= b ? a : b;

    public static MediaTime Clamp(MediaTime value, MediaTime min, MediaTime max) => Min(Max(value, min), max);

    public static MediaTime operator +(MediaTime a, MediaTime b) => new(a.Ticks + b.Ticks);

    public static MediaTime operator -(MediaTime a, MediaTime b) => new(a.Ticks - b.Ticks);

    public static MediaTime operator -(MediaTime a) => new(-a.Ticks);

    public static MediaTime operator *(MediaTime a, long factor) => new(a.Ticks * factor);

    public static MediaTime operator *(long factor, MediaTime a) => new(a.Ticks * factor);

    public static bool operator <(MediaTime a, MediaTime b) => a.Ticks < b.Ticks;

    public static bool operator >(MediaTime a, MediaTime b) => a.Ticks > b.Ticks;

    public static bool operator <=(MediaTime a, MediaTime b) => a.Ticks <= b.Ticks;

    public static bool operator >=(MediaTime a, MediaTime b) => a.Ticks >= b.Ticks;

    public override string ToString() => $"{TotalSeconds:0.######}s";

    internal static long RoundDiv(Int128 numerator, Int128 denominator)
    {
        if (denominator < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }

        var half = denominator / 2;
        return (long)(numerator >= 0 ? (numerator + half) / denominator : -((-numerator + half) / denominator));
    }

    internal static long FloorDiv(Int128 numerator, Int128 denominator)
    {
        var quotient = numerator / denominator;
        return (long)(numerator % denominator < 0 ? quotient - 1 : quotient);
    }
}
