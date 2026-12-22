using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Imaging;

/// <summary>
/// Which tolerance suits a picture. When it is right, the outline of the background goes along edges that can be seen. When
/// it is too low it wanders over the wall, and when it is too high, over the inside of what has to stay.
/// </summary>
internal static class ToleranceGuess
{
    public const int WhenUnsure = 16;

    private const int Least = 6;
    private const int Most = 60;
    private const int MostPixels = 300_000;

    /// <summary>With less than this marked, it has not even filled the background.</summary>
    private const double LeastArea = 0.05;

    /// <summary>With more than this, nothing is left.</summary>
    private const double MostArea = 0.99;

    /// <summary>An outline that gets this much longer has gone into something.</summary>
    private const double MostGrowth = 1.6;

    /// <summary>When less than this is left of the outlines that a lower tolerance followed, something was swallowed whole.</summary>
    private const double LeastKept = 0.95;

    /// <summary>Results this close to the best are as good: the one in the middle is the safest.</summary>
    private const double AsGood = 0.97;

    /// <param name="pixels">The picture.</param>
    /// <param name="reached">The lowest tolerance that marks each of its pixels.</param>
    public static int Of(PixelBuffer pixels, byte[] reached)
    {
        var step = BackgroundMap.StepFor(pixels.Width, pixels.Height, MostPixels);
        var small = BackgroundMap.Shrink(pixels, step);
        var (width, height) = (small.Width, small.Height);
        var levels = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                levels[(y * width) + x] = reached[(((y * step) + (step / 2)) * pixels.Width) + (x * step) + (step / 2)];
            }
        }

        var (area, length, contrast) = Outlines(small, levels);
        var scores = new double[Most + 1];
        var shortest = double.MaxValue;
        var followed = 0L;
        for (var t = Least; t <= Most; t++)
        {
            if (area[t] < levels.Length * LeastArea || area[t] > levels.Length * MostArea || length[t] == 0)
            {
                continue;
            }

            shortest = Math.Min(shortest, length[t]);
            if (length[t] <= shortest * MostGrowth && contrast[t] >= followed * LeastKept)
            {
                scores[t] = (double)contrast[t] / length[t];
                followed = Math.Max(followed, contrast[t]);
            }
        }

        var best = scores.Max();
        if (best <= 0)
        {
            return WhenUnsure;
        }

        var (from, to) = (Array.IndexOf(scores, best), Array.IndexOf(scores, best));
        while (from > Least && scores[from - 1] >= best * AsGood)
        {
            from--;
        }

        while (to < Most && scores[to + 1] >= best * AsGood)
        {
            to++;
        }

        return (from + to) / 2;
    }

    /// <summary>For every tolerance: how much is marked, how long its outline is, and the contrast added up along it.</summary>
    private static (long[] Area, long[] Length, long[] Contrast) Outlines(PixelBuffer pixels, byte[] levels)
    {
        var (width, height) = (pixels.Width, pixels.Height);
        var (area, length, contrast) = (new long[257], new long[257], new long[257]);
        foreach (var level in levels)
        {
            area[level]++;
        }

        for (var y = 1; y < height - 2; y++)
        {
            for (var x = 1; x < width - 2; x++)
            {
                var i = (y * width) + x;
                Add(i, i + 1, i - 1, i + 2);
                Add(i, i + width, i - width, i + (2 * width));
            }
        }

        for (var t = 1; t < area.Length; t++)
        {
            (area[t], length[t], contrast[t]) = (area[t] + area[t - 1], length[t] + length[t - 1], contrast[t] + contrast[t - 1]);
        }

        return (area, length, contrast);

        // The outline passes between two pixels for the tolerances that mark only one of them.
        void Add(int a, int b, int before, int after)
        {
            var (from, to) = (Math.Min(levels[a], levels[b]), Math.Max(levels[a], levels[b]));
            if (from != to)
            {
                var difference = BackgroundMap.Contrast(pixels.Pixels, before, after);
                (length[from], length[to], contrast[from], contrast[to]) = (length[from] + 1, length[to] - 1, contrast[from] + difference, contrast[to] - difference);
            }
        }
    }
}
