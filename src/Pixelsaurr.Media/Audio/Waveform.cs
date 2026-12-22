using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Audio;

/// <summary>Minimum and maximum sample amplitude per equal time bucket of a file's audio, used to draw its waveform.</summary>
public sealed record Waveform(string Path, MediaTime Duration, int BucketCount, float[] Min, float[] Max)
{
    public const int BucketsPerSecond = 50;
    public const int MinBuckets = 32;
    /// <summary>Two hours at full detail; longer files get wider buckets.</summary>
    public const int MaxBuckets = 2 * 60 * 60 * BucketsPerSecond;

    /// <summary>Buckets summed up in each entry of the coarse level, so that drawing hours of sound in one go is quick.</summary>
    public const int BlockBuckets = 64;

    private readonly float[] _blockMin = Coarsen(Min, Math.Min);
    private readonly float[] _blockMax = Coarsen(Max, Math.Max);

    public static int BucketCountFor(MediaTime duration) =>
        duration.Ticks <= 0
            ? 0
            : (int)Math.Clamp(Math.Ceiling(duration.TotalSeconds * BucketsPerSecond), MinBuckets, MaxBuckets);

    /// <summary>The extremes of the buckets from <paramref name="first"/> to <paramref name="last"/>, both included; never past zero.</summary>
    public (float Min, float Max) Range(int first, int last)
    {
        var (low, high) = (0f, 0f);
        for (var i = first; i <= last;)
        {
            if (i % BlockBuckets == 0 && i + BlockBuckets - 1 <= last)
            {
                low = Math.Min(low, _blockMin[i / BlockBuckets]);
                high = Math.Max(high, _blockMax[i / BlockBuckets]);
                i += BlockBuckets;
            }
            else
            {
                low = Math.Min(low, Min[i]);
                high = Math.Max(high, Max[i]);
                i++;
            }
        }

        return (low, high);
    }

    /// <summary>Replaces the peaks of a bucket, on the one thread that is redrawing this waveform.</summary>
    internal void Set(int bucket, float min, float max)
    {
        (Min[bucket], Max[bucket]) = (min, max);
        var block = bucket / BlockBuckets;
        var end = Math.Min(BucketCount, (block + 1) * BlockBuckets);
        var (low, high) = (0f, 0f);
        for (var i = block * BlockBuckets; i < end; i++)
        {
            low = Math.Min(low, Min[i]);
            high = Math.Max(high, Max[i]);
        }

        (_blockMin[block], _blockMax[block]) = (low, high);
    }

    public int BucketAt(MediaTime sourceTime)
    {
        if (Duration.Ticks <= 0 || BucketCount == 0)
        {
            return 0;
        }

        var index = Math.Floor((double)sourceTime.Ticks * BucketCount / Duration.Ticks);
        return (int)Math.Clamp(index, 0, BucketCount - 1);
    }

    private static float[] Coarsen(float[] values, Func<float, float, float> pick) =>
        [.. values.Chunk(BlockBuckets).Select(block => block.Aggregate(0f, pick))];
}
