namespace Pixelsaurr.Core.Timeline;

/// <summary>A frame rate as an exact fraction (30000/1001 is 29.97 fps). Frame n starts at <c>n × Denominator / Numerator</c> seconds.</summary>
public readonly record struct FrameRate(int Numerator, int Denominator)
{
    public static readonly FrameRate Fps24 = new(24, 1);
    public static readonly FrameRate Fps23976 = new(24000, 1001);
    public static readonly FrameRate Fps25 = new(25, 1);
    public static readonly FrameRate Fps30 = new(30, 1);
    public static readonly FrameRate Fps2997 = new(30000, 1001);
    public static readonly FrameRate Fps50 = new(50, 1);
    public static readonly FrameRate Fps60 = new(60, 1);
    public static readonly FrameRate Fps5994 = new(60000, 1001);

    private static readonly FrameRate[] Standard = [Fps24, Fps23976, Fps25, Fps30, Fps2997, Fps50, Fps60, Fps5994, new(48, 1), new(15, 1), new(12, 1)];

    public double Value => (double)Numerator / Denominator;

    public bool IsValid => Numerator > 0 && Denominator > 0;

    /// <summary>True if every frame boundary is a whole tick (always so for the standard rates).</summary>
    public bool IsExact => (MediaTime.TicksPerSecond * Denominator) % Numerator == 0;

    public MediaTime FrameDuration => FrameToTime(1);

    /// <summary>Start time of frame <paramref name="frame"/> (0-based).</summary>
    public MediaTime FrameToTime(long frame) =>
        new(MediaTime.RoundDiv((Int128)frame * Denominator * MediaTime.TicksPerSecond, Numerator));

    /// <summary>Index of the frame being displayed at <paramref name="time"/>: the last frame that starts at or before it.</summary>
    public long TimeToFrame(MediaTime time) =>
        MediaTime.FloorDiv((Int128)time.Ticks * Numerator, (Int128)Denominator * MediaTime.TicksPerSecond);

    /// <summary>The closest frame boundary.</summary>
    public MediaTime SnapToFrame(MediaTime time) =>
        FrameToTime(MediaTime.RoundDiv((Int128)time.Ticks * Numerator, (Int128)Denominator * MediaTime.TicksPerSecond));

    public MediaTime FloorToFrame(MediaTime time) => FrameToTime(TimeToFrame(time));

    /// <summary>Maps a fractional rate such as 29.97 to its exact standard rate; other values become thousandths.</summary>
    public static FrameRate FromDouble(double framesPerSecond)
    {
        if (!(framesPerSecond > 0) || double.IsInfinity(framesPerSecond))
        {
            throw new ArgumentOutOfRangeException(nameof(framesPerSecond));
        }

        foreach (var rate in Standard)
        {
            if (Math.Abs(rate.Value - framesPerSecond) < 0.005)
            {
                return rate;
            }
        }

        var numerator = (int)Math.Round(framesPerSecond * 1000);
        var gcd = Gcd(numerator, 1000);
        return new FrameRate(numerator / gcd, 1000 / gcd);
    }

    /// <summary>HH:MM:SS:FF, with frames counted at the nominal rate.</summary>
    public string Timecode(MediaTime time)
    {
        var frame = TimeToFrame(MediaTime.Max(time, MediaTime.Zero));
        var nominal = (long)Math.Round(Value);
        var frames = frame % nominal;
        var seconds = frame / nominal;
        return $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}:{frames:00}";
    }

    public override string ToString() => Denominator == 1 ? $"{Numerator} fps" : $"{Value:0.###} fps";

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
}
