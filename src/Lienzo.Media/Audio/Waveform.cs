using Lienzo.Core.Timeline;

namespace Lienzo.Media.Audio;

/// <summary>Minimum and maximum sample amplitude per equal time bucket of a file's audio, used to draw its waveform.</summary>
public sealed record Waveform(string Path, MediaTime Duration, int BucketCount, float[] Min, float[] Max)
{
    public const int BucketsPerSecond = 50;
    public const int MinBuckets = 32;
    public const int MaxBuckets = 4096;

    public static int BucketCountFor(MediaTime duration) =>
        duration.Ticks <= 0
            ? 0
            : (int)Math.Clamp(Math.Ceiling(duration.TotalSeconds * BucketsPerSecond), MinBuckets, MaxBuckets);

    public int BucketAt(MediaTime sourceTime)
    {
        if (Duration.Ticks <= 0 || BucketCount == 0)
        {
            return 0;
        }

        var index = Math.Floor((double)sourceTime.Ticks * BucketCount / Duration.Ticks);
        return (int)Math.Clamp(index, 0, BucketCount - 1);
    }
}
