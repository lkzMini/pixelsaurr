namespace Pixelsaurr.Core.Timeline;

/// <summary>A stretch of the timeline.</summary>
public readonly record struct TimeRange(MediaTime Start, MediaTime End)
{
    public MediaTime Length => End - Start;
}

/// <summary>
/// Finds the pauses and the speech in the loudness of a voice, given as one level in decibels for every
/// <see cref="StepsPerSecond"/>th of a second.
/// </summary>
public static class Silences
{
    public const int StepsPerSecond = 100;

    /// <summary>The level where there is no sound at all.</summary>
    public const float Nothing = -120;

    /// <summary>Kept on each side of a pause, so that no word loses its beginning or its end.</summary>
    public const double PaddingSeconds = 0.15;

    /// <summary>A click or a tap this short does not interrupt a pause.</summary>
    private const int BlipSteps = 8;

    /// <summary>
    /// The pauses that last at least <paramref name="minimumSeconds"/>, already shortened by the padding.
    /// </summary>
    /// <param name="sensitivity">0 cuts only what is almost mute; 1 also takes low noise and breathing for silence.</param>
    public static IReadOnlyList<(double Start, double End)> Find(IReadOnlyList<float> levels, double sensitivity, double minimumSeconds)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (Threshold(levels, sensitivity) is not { } threshold)
        {
            return [];
        }

        var found = new List<(double, double)>();
        foreach (var (start, end) in QuietRuns(levels, threshold))
        {
            if (end - start < minimumSeconds * StepsPerSecond)
            {
                continue;
            }

            var from = start / (double)StepsPerSecond + (start == 0 ? 0 : PaddingSeconds);
            var to = end / (double)StepsPerSecond - (end == levels.Count ? 0 : PaddingSeconds);
            if (to > from)
            {
                found.Add((from, to));
            }
        }

        return found;
    }

    /// <summary>Where somebody speaks, with the short breaths between words left inside.</summary>
    public static IReadOnlyList<(double Start, double End)> Speech(IReadOnlyList<float> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        if (Threshold(levels, 0.5) is not { } threshold)
        {
            return [];
        }

        var spoken = new List<(int Start, int End)>();
        var from = 0;
        foreach (var (start, end) in QuietRuns(levels, threshold).Where(r => r.End - r.Start >= StepsPerSecond * 6 / 10))
        {
            if (start > from)
            {
                spoken.Add((from, start));
            }

            from = end;
        }

        if (from < levels.Count)
        {
            spoken.Add((from, levels.Count));
        }

        return [.. spoken.Where(s => s.End - s.Start >= StepsPerSecond * 15 / 100)
            .Select(s => (s.Start / (double)StepsPerSecond, s.End / (double)StepsPerSecond))];
    }

    /// <summary>Between the quiet moments and the speech of this recording; null when there is nothing that sounds like speech.</summary>
    private static double? Threshold(IReadOnlyList<float> levels, double sensitivity)
    {
        var sorted = levels.Order().ToList();
        var audible = sorted.Where(l => l > -90).ToList();
        if (audible.Count == 0)
        {
            return null;
        }

        double speech = audible[audible.Count * 95 / 100];
        if (speech < -55)
        {
            return null;
        }

        var floor = Math.Max(-100, (double)sorted[sorted.Count / 10]);
        var share = 0.1 + 0.5 * Math.Clamp(sensitivity, 0, 1);
        return Math.Clamp(floor + (speech - floor) * share, speech - 45, speech - 8);
    }

    private static List<(int Start, int End)> QuietRuns(IReadOnlyList<float> levels, double threshold)
    {
        var runs = new List<(int Start, int End)>();
        var start = -1;
        for (var i = 0; i <= levels.Count; i++)
        {
            if (i < levels.Count && levels[i] < threshold)
            {
                if (start < 0)
                {
                    start = i;
                }
            }
            else if (start >= 0)
            {
                if (runs.Count > 0 && start - runs[^1].End <= BlipSteps)
                {
                    runs[^1] = (runs[^1].Start, i);
                }
                else
                {
                    runs.Add((start, i));
                }

                start = -1;
            }
        }

        return runs;
    }
}
