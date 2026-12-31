using System.Collections.Immutable;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Timeline;

public static partial class TimelineEditor
{
    /// <summary>
    /// Takes <paramref name="ranges"/> out of the timeline and closes the gaps. Video, linked sound and the rows in
    /// <paramref name="voiceTracks"/> are cut in pieces. Titles, stills and loose sound on other rows (music) are not
    /// chopped: they start and end where those moments land, and the music plays on without jumps.
    /// </summary>
    public static TimelineEdit CutRanges(VideoDocument document, IReadOnlyList<TimeRange> ranges, IReadOnlyCollection<Guid> voiceTracks)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ranges);
        ArgumentNullException.ThrowIfNull(voiceTracks);
        var cuts = Merge(document.Settings.FrameRate, ranges);
        if (cuts.Count == 0)
        {
            return new TimelineEdit([]);
        }

        var pieces = new Dictionary<Guid, List<Clip>>();
        foreach (var track in document.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                var carried = clip.Title is not null || clip.Frozen
                    || document.FindMedia(clip.MediaId)?.Kind is MediaKind.Image
                    || track.Kind == TrackKind.Audio && clip.LinkedClipId is null && !voiceTracks.Contains(track.Id);
                pieces[clip.Id] = carried ? Carried(clip, cuts) : Chopped(clip, cuts);
            }
        }

        // A piece of picture stays linked to the piece of sound that starts with it.
        var partners = pieces.ToDictionary(p => p.Key, p => p.Value.ToDictionary(c => c.Start, c => c.Id));
        var changes = new List<TrackChange>();
        foreach (var track in document.Tracks)
        {
            var after = track.Clips
                .SelectMany(clip => pieces[clip.Id].Select(piece => piece with
                {
                    LinkedClipId = clip.LinkedClipId is { } partner && partners.TryGetValue(partner, out var starts)
                        && starts.TryGetValue(piece.Start, out var id) ? id : null,
                }))
                .ToImmutableArray();
            if (!after.SequenceEqual(track.Clips))
            {
                changes.Add(new TrackChange(track, track.Clips, after));
            }
        }

        var markers = document.Markers.Select(m => m with { Time = AfterCuts(m.Time, cuts) }).DistinctBy(m => m.Time).ToImmutableArray();
        return new TimelineEdit(changes) { Markers = markers.SequenceEqual(document.Markers) ? null : (document.Markers, markers) };
    }

    /// <summary>Where a moment of the timeline is once <paramref name="cuts"/> (sorted, apart) are gone.</summary>
    public static MediaTime AfterCuts(MediaTime time, IReadOnlyList<TimeRange> cuts)
    {
        ArgumentNullException.ThrowIfNull(cuts);
        var removed = MediaTime.Zero;
        foreach (var cut in cuts)
        {
            if (cut.Start >= time)
            {
                break;
            }

            removed += MediaTime.Min(time, cut.End) - cut.Start;
        }

        return time - removed;
    }

    /// <summary>The ranges on the frame grid, sorted and joined where they touch.</summary>
    public static IReadOnlyList<TimeRange> Merge(FrameRate frames, IReadOnlyList<TimeRange> ranges)
    {
        var merged = new List<TimeRange>();
        foreach (var range in ranges.Select(r => new TimeRange(MediaTime.Max(frames.SnapToFrame(r.Start), MediaTime.Zero), frames.SnapToFrame(r.End)))
            .Where(r => r.End > r.Start).OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                merged[^1] = merged[^1] with { End = MediaTime.Max(merged[^1].End, range.End) };
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
    }

    private static List<Clip> Carried(Clip clip, IReadOnlyList<TimeRange> cuts)
    {
        var start = AfterCuts(clip.Start, cuts);
        var end = AfterCuts(clip.End, cuts);
        return end > start ? [clip with { Start = start, Duration = end - start }] : [];
    }

    private static List<Clip> Chopped(Clip clip, IReadOnlyList<TimeRange> cuts)
    {
        var kept = new List<TimeRange>();
        var from = clip.Start;
        foreach (var cut in cuts.Where(c => c.End > clip.Start && c.Start < clip.End))
        {
            if (cut.Start > from)
            {
                kept.Add(new TimeRange(from, cut.Start));
            }

            from = cut.End;
        }

        if (from < clip.End)
        {
            kept.Add(new TimeRange(from, clip.End));
        }

        return [.. kept.Select((range, index) => clip with
        {
            Id = index == 0 ? clip.Id : Guid.NewGuid(),
            Start = AfterCuts(range.Start, cuts),
            SourceIn = clip.ToSourceTime(range.Start),
            Duration = range.Length,
            FadeIn = range.Start == clip.Start ? clip.FadeIn : MediaTime.Zero,
            TransitionIn = range.Start == clip.Start ? clip.TransitionIn : null,
            FadeOut = range.End == clip.End ? clip.FadeOut : MediaTime.Zero,
            TransitionOut = range.End == clip.End ? clip.TransitionOut : null,
        })];
    }
}
