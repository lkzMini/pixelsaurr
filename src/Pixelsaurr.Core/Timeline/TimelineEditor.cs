using System.Collections.Immutable;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Timeline;

public enum TrimEdge
{
    Start,
    End,
}

/// <summary>The clip lists of the tracks an edit touches, before and after it.</summary>
public sealed record TimelineEdit(IReadOnlyList<TrackChange> Changes)
{
    public bool IsEmpty => Changes.Count == 0 && Markers is null;

    /// <summary>The markers before and after, when the edit moves them.</summary>
    public (ImmutableArray<Marker> Before, ImmutableArray<Marker> After)? Markers { get; init; }

    /// <summary>Id of a clip the edit created or moved that the UI may want to select, if any.</summary>
    public IReadOnlyList<Guid> ResultingClipIds { get; init; } = [];
}

public sealed record TrackChange(Track Track, ImmutableArray<Clip> Before, ImmutableArray<Clip> After);

/// <summary>Undoable swap of clip lists. Every timeline edit is one of these, so undo is exact by construction.</summary>
public sealed class TimelineEditCommand(VideoDocument document, TimelineEdit edit, string description) : IUndoableCommand
{
    private readonly TimelineEdit edit = edit with
    {
        Changes = [.. edit.Changes.Select(c => c.Track.Kind == TrackKind.Video ? c with { After = Transitions.Normalize(c.After) } : c)],
    };

    public string Description => description;

    public long EstimatedBytes => edit.Changes.Sum(c => (long)(c.Before.Length + c.After.Length) * 160);

    public void Execute() => Apply(after: true);

    public void Undo() => Apply(after: false);

    private void Apply(bool after)
    {
        foreach (var change in edit.Changes)
        {
            change.Track.Clips = after ? change.After : change.Before;
        }

        if (edit.Markers is { } markers)
        {
            document.Markers = after ? markers.After : markers.Before;
        }

        document.RaiseTimelineChanged();
    }
}

/// <summary>
/// Pure timeline editing rules: placing, moving, trimming, splitting and deleting clips on the project's frame grid.
/// Each method computes a <see cref="TimelineEdit"/> without touching the document; run it through
/// <see cref="TimelineEditCommand"/> to apply it with undo.
/// </summary>
public static partial class TimelineEditor
{
    /// <summary>Default length of a still image on the timeline.</summary>
    public static MediaTime StillDuration => MediaReference.DefaultStillDuration;

    public static TimelineEdit AddMedia(VideoDocument document, MediaReference media, MediaTime? at = null)
    {
        var frames = document.Settings.FrameRate;
        var length = frames.FloorToFrame(media.SourceLength ?? StillDuration);
        if (length < frames.FrameDuration)
        {
            length = frames.FrameDuration;
        }

        var changes = new List<TrackChange>();
        var created = new List<Guid>();
        var videoId = Guid.NewGuid();
        var audioId = Guid.NewGuid();
        var withAudio = media.Kind == MediaKind.Video && media.HasAudio;
        if (at is null && withAudio)
        {
            // Appending a linked pair: if no audio track is free where the video lands, both start after the audio.
            var videoEnd = document.Tracks.First(t => t.Kind == TrackKind.Video).End;
            var audioTrack = FirstTrackFree(document, TrackKind.Audio, videoEnd, length);
            if (audioTrack.Clips.Any(c => c.Start < videoEnd + length && videoEnd < c.End))
            {
                at = MediaTime.Max(videoEnd, audioTrack.End);
            }
        }

        if (media.Kind != MediaKind.Audio)
        {
            var track = FirstTrackFree(document, TrackKind.Video, at, length);
            var start = at is { } fixedStart ? frames.SnapToFrame(fixedStart) : track.End;
            var clip = new Clip(videoId, media.Id, start, MediaTime.Zero, length) { LinkedClipId = withAudio ? audioId : null };
            changes.Add(Insert(track, clip));
            created.Add(clip.Id);
            at ??= start;
        }

        if (media.Kind == MediaKind.Audio || withAudio)
        {
            var track = FirstTrackFree(document, TrackKind.Audio, at, length);
            var start = at is { } fixedStart ? frames.SnapToFrame(fixedStart) : track.End;
            var clip = new Clip(audioId, media.Id, start, MediaTime.Zero, length) { LinkedClipId = media.Kind == MediaKind.Video ? videoId : null };
            changes.Add(Insert(track, clip));
            created.Add(clip.Id);
        }

        return new TimelineEdit(changes) { ResultingClipIds = created };
    }

    /// <summary>
    /// Adds a title clip on <paramref name="track"/> at <paramref name="at"/> (or at the end of the track when null),
    /// lasting as long as a still unless it is trimmed later. The caller chooses a track that is free there.
    /// </summary>
    public static TimelineEdit AddTitle(VideoDocument document, Guid mediaId, TitleSettings title, Track track, MediaTime? at = null)
    {
        var frames = document.Settings.FrameRate;
        var length = frames.FloorToFrame(StillDuration);
        if (length < frames.FrameDuration)
        {
            length = frames.FrameDuration;
        }

        var start = at is { } time ? MediaTime.Max(frames.SnapToFrame(time), MediaTime.Zero) : track.End;
        var clip = new Clip(Guid.NewGuid(), mediaId, start, MediaTime.Zero, length) { Title = title };
        return new TimelineEdit([Insert(track, clip)]) { ResultingClipIds = [clip.Id] };
    }

    /// <summary>Puts <paramref name="clips"/> in place of everything on the subtitles row.</summary>
    public static TimelineEdit SetSubtitles(Track track, IReadOnlyList<Clip> clips)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(clips);
        return new TimelineEdit([new TrackChange(track, track.Clips, Sorted([.. clips]))]);
    }

    /// <summary>
    /// Places a recording on <paramref name="track"/>. It replaces only the stretch it overlaps: clips there are cut back,
    /// split or removed. A cut clip loses the link to its video, which is left as it was. No media file is touched.
    /// </summary>
    public static TimelineEdit PlaceRecording(VideoDocument document, Guid mediaId, Track track, MediaTime start, MediaTime duration)
    {
        var end = start + duration;
        var after = new List<Clip>();
        var unlinked = new HashSet<Guid>();
        foreach (var clip in track.Clips)
        {
            if (clip.End <= start || clip.Start >= end)
            {
                after.Add(clip);
                continue;
            }

            if (clip.LinkedClipId is { } partner)
            {
                unlinked.Add(partner);
            }

            if (clip.Start < start)
            {
                after.Add(clip with { Duration = start - clip.Start, FadeOut = MediaTime.Zero, LinkedClipId = null });
            }

            if (clip.End > end)
            {
                after.Add(clip with
                {
                    Id = clip.Start < start ? Guid.NewGuid() : clip.Id,
                    Start = end,
                    SourceIn = clip.ToSourceTime(end),
                    Duration = clip.End - end,
                    FadeIn = MediaTime.Zero,
                    LinkedClipId = null,
                });
            }
        }

        var take = new Clip(Guid.NewGuid(), mediaId, start, MediaTime.Zero, duration);
        after.Add(take);
        var changes = new List<TrackChange> { new(track, track.Clips, Sorted(after)) };
        foreach (var other in document.Tracks.Where(t => t != track && t.Clips.Any(c => unlinked.Contains(c.Id))))
        {
            changes.Add(new TrackChange(other, other.Clips, [.. other.Clips.Select(c => unlinked.Contains(c.Id) ? c with { LinkedClipId = null } : c)]));
        }

        return new TimelineEdit(changes) { ResultingClipIds = [take.Id] };
    }

    /// <summary>Splits every clip that straddles <paramref name="at"/> (or only <paramref name="onlyClips"/> and their linked partners).</summary>
    public static TimelineEdit Split(VideoDocument document, MediaTime at, IReadOnlyCollection<Guid>? onlyClips = null)
    {
        var frames = document.Settings.FrameRate;
        at = frames.SnapToFrame(at);
        var targets = new HashSet<Guid>();
        foreach (var track in document.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (clip.Start < at && at < clip.End && (onlyClips is null || onlyClips.Contains(clip.Id)))
                {
                    targets.Add(clip.Id);
                    if (clip.LinkedClipId is { } partner && document.FindClip(partner) is { Clip: var other } && other.Start < at && at < other.End)
                    {
                        targets.Add(partner);
                    }
                }
            }
        }

        var rightIds = targets.ToDictionary(id => id, _ => Guid.NewGuid());
        var changes = new List<TrackChange>();
        var created = new List<Guid>();
        foreach (var track in document.Tracks)
        {
            if (!track.Clips.Any(c => targets.Contains(c.Id)))
            {
                continue;
            }

            var after = ImmutableArray.CreateBuilder<Clip>();
            foreach (var clip in track.Clips)
            {
                if (!targets.Contains(clip.Id))
                {
                    after.Add(clip);
                    continue;
                }

                var leftDuration = at - clip.Start;
                var linkedRight = clip.LinkedClipId is { } l && rightIds.TryGetValue(l, out var partnerRight) ? partnerRight : (Guid?)null;
                after.Add(clip with { Duration = leftDuration, FadeOut = MediaTime.Zero, TransitionOut = null });
                var right = clip with
                {
                    Id = rightIds[clip.Id],
                    Start = at,
                    SourceIn = clip.ToSourceTime(at),
                    Duration = clip.Duration - leftDuration,
                    FadeIn = MediaTime.Zero,
                    TransitionIn = null,
                    LinkedClipId = clip.LinkedClipId is null ? null : linkedRight,
                };
                after.Add(right);
                created.Add(right.Id);
            }

            changes.Add(new TrackChange(track, track.Clips, after.ToImmutable()));
        }

        return new TimelineEdit(changes) { ResultingClipIds = created };
    }

    /// <summary>
    /// Moves clips by <paramref name="delta"/> (clamped so nothing overlaps or goes before 0) and optionally puts
    /// <paramref name="primary"/> on another track of the same kind. Linked partners follow in time. Returns the edit and the delta applied.
    /// </summary>
    public static (TimelineEdit Edit, MediaTime AppliedDelta) Move(
        VideoDocument document, IReadOnlyCollection<Guid> clipIds, MediaTime delta, Guid? primary = null, Track? targetTrack = null)
    {
        var frames = document.Settings.FrameRate;
        delta = frames.SnapToFrame(delta);
        var moving = WithLinked(document, clipIds);
        var destination = new Dictionary<Guid, Track>();
        foreach (var track in document.Tracks)
        {
            foreach (var clip in track.Clips.Where(c => moving.Contains(c.Id)))
            {
                destination[clip.Id] = track;
            }
        }

        if (primary is { } primaryId && targetTrack is not null && destination.TryGetValue(primaryId, out var from) && from.Kind == targetTrack.Kind)
        {
            destination[primaryId] = targetTrack;
        }

        var high = MediaTime.MaxValue;
        var low = new MediaTime(long.MinValue);
        foreach (var id in moving)
        {
            var clip = document.FindClip(id)!.Value.Clip;
            low = MediaTime.Max(low, -clip.Start);
            foreach (var other in destination[id].Clips.Where(o => !moving.Contains(o.Id)))
            {
                if (other.End <= clip.Start)
                {
                    low = MediaTime.Max(low, other.End - clip.Start);
                }
                else if (other.Start >= clip.End)
                {
                    high = MediaTime.Min(high, other.Start - clip.End);
                }
                else
                {
                    return (new TimelineEdit([]), MediaTime.Zero);
                }
            }
        }

        // They all move by the same amount, so two of them clash only if the change of track puts them together.
        var landed = moving.Select(id => (Track: destination[id], document.FindClip(id)!.Value.Clip)).OrderBy(m => m.Clip.Start).ToList();
        foreach (var track in destination.Values.Distinct())
        {
            var onTrack = landed.Where(m => m.Track == track).Select(m => m.Clip).ToList();
            if (onTrack.Zip(onTrack.Skip(1)).Any(p => p.Second.Start < p.First.End))
            {
                return (new TimelineEdit([]), MediaTime.Zero);
            }
        }

        var applied = MediaTime.Clamp(delta, low, high);

        var affected = destination.Values.Concat(destination.Keys.Select(k => document.FindClip(k)!.Value.Track)).Distinct().ToList();
        var changes = new List<TrackChange>();
        foreach (var track in affected)
        {
            var after = track.Clips.Where(c => !moving.Contains(c.Id)).ToList();
            foreach (var id in moving.Where(m => destination[m] == track))
            {
                var clip = document.FindClip(id)!.Value.Clip;
                after.Add(clip with { Start = clip.Start + applied });
            }

            var sorted = Sorted(after);
            if (!sorted.SequenceEqual(track.Clips))
            {
                changes.Add(new TrackChange(track, track.Clips, sorted));
            }
        }

        return (new TimelineEdit(changes) { ResultingClipIds = [.. moving] }, applied);
    }

    /// <summary>Moves one edge of a clip (and of its linked partner, if they are in step), within the source and the neighbors.</summary>
    public static TimelineEdit Trim(VideoDocument document, Guid clipId, TrimEdge edge, MediaTime newEdge)
    {
        if (document.FindClip(clipId) is not { } found)
        {
            return new TimelineEdit([]);
        }

        var frames = document.Settings.FrameRate;
        var group = new List<(Track Track, Clip Clip)> { found };
        if (found.Clip.LinkedClipId is { } partnerId && document.FindClip(partnerId) is { } partner
            && partner.Clip.Start == found.Clip.Start && partner.Clip.Duration == found.Clip.Duration && partner.Clip.SourceIn == found.Clip.SourceIn && partner.Clip.Speed == found.Clip.Speed)
        {
            group.Add(partner);
        }

        newEdge = frames.SnapToFrame(newEdge);
        var delta = edge == TrimEdge.Start ? newEdge - found.Clip.Start : newEdge - found.Clip.End;
        var minimum = frames.FrameDuration;
        var lowDelta = new MediaTime(long.MinValue);
        var highDelta = MediaTime.MaxValue;
        foreach (var (track, clip) in group)
        {
            var source = clip.Frozen ? null : document.FindMedia(clip.MediaId)?.SourceLength;
            var neighbors = track.Clips.Where(c => c.Id != clip.Id).ToList();
            if (edge == TrimEdge.Start)
            {
                var previousEnd = neighbors.Where(c => c.End <= clip.Start).Select(c => c.End).DefaultIfEmpty().Max();
                lowDelta = MediaTime.Max(lowDelta, previousEnd - clip.Start);
                if (source is not null)
                {
                    lowDelta = MediaTime.Max(lowDelta, -frames.FloorToFrame(clip.SourceIn.Scaled(1 / clip.Speed)));
                }

                highDelta = MediaTime.Min(highDelta, clip.Duration - minimum);
            }
            else
            {
                var next = neighbors.Where(c => c.Start >= clip.End).Select(c => c.Start).DefaultIfEmpty(MediaTime.MaxValue).Min();
                if (next != MediaTime.MaxValue)
                {
                    highDelta = MediaTime.Min(highDelta, next - clip.End);
                }

                if (source is { } length)
                {
                    highDelta = MediaTime.Min(highDelta, frames.FloorToFrame((length - clip.SourceIn).Scaled(1 / clip.Speed)) - clip.Duration);
                }

                lowDelta = MediaTime.Max(lowDelta, minimum - clip.Duration);
            }
        }

        delta = MediaTime.Clamp(delta, lowDelta, highDelta);
        if (delta == MediaTime.Zero)
        {
            return new TimelineEdit([]);
        }

        var changes = new List<TrackChange>();
        foreach (var (track, clip) in group)
        {
            var trimmed = edge == TrimEdge.Start
                ? clip with
                {
                    Start = clip.Start + delta,
                    SourceIn = document.FindMedia(clip.MediaId)?.Kind is MediaKind.Image or MediaKind.Title ? MediaTime.Zero
                        : clip.Frozen ? clip.SourceIn
                        : MediaTime.Max(clip.SourceIn + delta.Scaled(clip.Speed), MediaTime.Zero),
                    Duration = clip.Duration - delta,
                }
                : clip with { Duration = clip.Duration + delta };
            changes.Add(new TrackChange(track, track.Clips, Sorted(track.Clips.Select(c => c.Id == clip.Id ? trimmed : c))));
        }

        return new TimelineEdit(changes) { ResultingClipIds = [.. group.Select(g => g.Clip.Id)] };
    }

    /// <summary>
    /// Plays a clip (and its linked sound) faster or slower. The same part of the file is used, so the clip gets shorter
    /// or longer, and what comes after it on its rows moves along.
    /// </summary>
    public static TimelineEdit SetSpeed(VideoDocument document, Guid clipId, double speed)
    {
        ArgumentNullException.ThrowIfNull(document);
        speed = Math.Clamp(speed, Clip.MinSpeed, Clip.MaxSpeed);
        if (document.FindClip(clipId) is not { } found || found.Clip.Title is not null || found.Clip.Frozen
            || document.FindMedia(found.Clip.MediaId) is not { SourceLength: not null } media || found.Clip.Speed == speed)
        {
            return new TimelineEdit([]);
        }

        var frames = document.Settings.FrameRate;
        var clip = found.Clip;
        var duration = frames.SnapToFrame(clip.Duration.Scaled(clip.Speed / speed));
        if (media.SourceLength is { } length)
        {
            duration = MediaTime.Min(duration, frames.FloorToFrame((length - clip.SourceIn).Scaled(1 / speed)));
        }

        duration = MediaTime.Max(duration, frames.FrameDuration);
        var group = new HashSet<Guid> { clip.Id };
        if (clip.LinkedClipId is { } partner && document.FindClip(partner) is { } other && other.Clip.Start == clip.Start && other.Clip.Duration == clip.Duration)
        {
            group.Add(partner);
        }

        var delta = duration - clip.Duration;
        var changes = document.Tracks
            .Where(t => t.Clips.Any(c => group.Contains(c.Id)))
            .Select(t => new TrackChange(t, t.Clips, [.. t.Clips.Select(c =>
                group.Contains(c.Id) ? c with { Speed = speed, Duration = duration }
                : c.Start >= clip.End ? c with { Start = c.Start + delta }
                : c)]))
            .ToList();
        return new TimelineEdit(changes) { ResultingClipIds = [.. group] };
    }

    /// <summary>
    /// Holds the picture seen at <paramref name="at"/> for <paramref name="length"/>: the clip there is split, the still
    /// goes in between and everything that starts from then on moves along. Sound that is already playing goes on.
    /// </summary>
    public static TimelineEdit Freeze(VideoDocument document, MediaTime at, MediaTime length)
    {
        ArgumentNullException.ThrowIfNull(document);
        var frames = document.Settings.FrameRate;
        at = frames.SnapToFrame(at);
        length = MediaTime.Max(frames.SnapToFrame(length), frames.FrameDuration);
        var found = document.Tracks.Where(t => t.Kind == TrackKind.Video).Reverse()
            .Select(t => (Track: t, Clip: t.Clips.FirstOrDefault(c => c.Title is null && c.Contains(at))))
            .FirstOrDefault(f => f.Clip is not null);
        if (found.Clip is not { Frozen: false } clip || document.FindMedia(clip.MediaId)?.Kind != MediaKind.Video)
        {
            return new TimelineEdit([]);
        }

        var still = new Clip(Guid.NewGuid(), clip.MediaId, at, clip.ToSourceTime(at), length) { Color = clip.Color, Frozen = true };
        var split = new HashSet<Guid> { clip.Id };
        if (clip.LinkedClipId is { } partner && document.FindClip(partner) is { Clip: var sound } && sound.Contains(at))
        {
            split.Add(partner);
        }

        var rightIds = split.ToDictionary(id => id, _ => Guid.NewGuid());
        var changes = new List<TrackChange>();
        foreach (var track in document.Tracks)
        {
            var after = new List<Clip>();
            foreach (var one in track.Clips)
            {
                if (split.Contains(one.Id) && one.Start < at)
                {
                    after.Add(one with { Duration = at - one.Start, FadeOut = MediaTime.Zero, TransitionOut = null });
                    after.Add(one with
                    {
                        Id = rightIds[one.Id],
                        Start = at + length,
                        SourceIn = one.ToSourceTime(at),
                        Duration = one.End - at,
                        FadeIn = MediaTime.Zero,
                        TransitionIn = null,
                        LinkedClipId = one.LinkedClipId is { } link && rightIds.TryGetValue(link, out var right) ? right : null,
                    });
                }
                else
                {
                    after.Add(one.Start >= at ? one with { Start = one.Start + length } : one);
                }
            }

            if (track == found.Track)
            {
                after.Add(still);
            }

            if (!after.SequenceEqual(track.Clips))
            {
                changes.Add(new TrackChange(track, track.Clips, Sorted(after)));
            }
        }

        var markers = document.Markers.Select(m => m.Time > at ? m with { Time = m.Time + length } : m).ToImmutableArray();
        return new TimelineEdit(changes)
        {
            ResultingClipIds = [still.Id],
            Markers = markers.SequenceEqual(document.Markers) ? null : (document.Markers, markers),
        };
    }

    /// <summary>
    /// Removes clips and their linked partners. With <paramref name="ripple"/> the later clips of the affected tracks
    /// shift left to close each gap.
    /// </summary>
    public static TimelineEdit Delete(VideoDocument document, IReadOnlyCollection<Guid> clipIds, bool ripple)
    {
        var removing = WithLinked(document, clipIds);
        var changes = new List<TrackChange>();
        foreach (var track in document.Tracks)
        {
            if (!track.Clips.Any(c => removing.Contains(c.Id)))
            {
                continue;
            }

            var after = ImmutableArray.CreateBuilder<Clip>();
            var shift = MediaTime.Zero;
            foreach (var clip in track.Clips)
            {
                if (removing.Contains(clip.Id))
                {
                    if (ripple)
                    {
                        shift += clip.Duration;
                    }

                    continue;
                }

                after.Add(clip with { Start = clip.Start - shift });
            }

            changes.Add(new TrackChange(track, track.Clips, after.ToImmutable()));
        }

        return new TimelineEdit(changes);
    }

    /// <summary>Unlinks clips from their audio (or video) so each can be moved, trimmed and deleted on its own.</summary>
    public static TimelineEdit SeparateAudio(VideoDocument document, params IReadOnlyCollection<Guid> clipIds)
    {
        var separated = WithLinked(document, clipIds);
        separated.RemoveWhere(id => document.FindClip(id)?.Clip.LinkedClipId is not { } partner || document.FindClip(partner) is null);
        var changes = document.Tracks
            .Where(t => t.Clips.Any(c => separated.Contains(c.Id)))
            .Select(t => new TrackChange(t, t.Clips, [.. t.Clips.Select(c => separated.Contains(c.Id) ? c with { LinkedClipId = null } : c)]))
            .ToList();
        return new TimelineEdit(changes) { ResultingClipIds = [.. separated] };
    }

    /// <summary>Times other edits can snap to: 0, the playhead and the edges of every clip not in <paramref name="exclude"/>.</summary>
    public static IReadOnlyList<MediaTime> SnapPoints(VideoDocument document, MediaTime playhead, IReadOnlyCollection<Guid>? exclude = null)
    {
        var points = new List<MediaTime> { MediaTime.Zero, playhead };
        foreach (var clip in document.Tracks.SelectMany(t => t.Clips).Where(c => exclude is null || !exclude.Contains(c.Id)))
        {
            points.Add(clip.Start);
            points.Add(clip.End);
        }

        return points;
    }

    /// <summary>
    /// Offset that aligns the nearest of <paramref name="edges"/> to the nearest of <paramref name="points"/>, if closer than
    /// <paramref name="threshold"/>; otherwise zero.
    /// </summary>
    public static MediaTime SnapOffset(IEnumerable<MediaTime> edges, IReadOnlyList<MediaTime> points, MediaTime threshold)
    {
        var best = MediaTime.Zero;
        var bestDistance = threshold;
        var found = false;
        foreach (var edge in edges)
        {
            foreach (var point in points)
            {
                var offset = point - edge;
                var distance = new MediaTime(Math.Abs(offset.Ticks));
                if (distance <= bestDistance && (!found || distance < bestDistance))
                {
                    best = offset;
                    bestDistance = distance;
                    found = true;
                }
            }
        }

        return best;
    }

    private static HashSet<Guid> WithLinked(VideoDocument document, IEnumerable<Guid> ids)
    {
        var set = new HashSet<Guid>(ids);
        foreach (var id in set.ToList())
        {
            if (document.FindClip(id)?.Clip.LinkedClipId is { } partner && document.FindClip(partner) is not null)
            {
                set.Add(partner);
            }
        }

        return set;
    }

    private static Track FirstTrackFree(VideoDocument document, TrackKind kind, MediaTime? at, MediaTime length)
    {
        var tracks = document.Tracks.Where(t => t.Kind == kind).ToList();
        if (at is not { } start)
        {
            return tracks[0];
        }

        return tracks.FirstOrDefault(t => !t.Clips.Any(c => c.Start < start + length && start < c.End)) ?? tracks[0];
    }

    private static TrackChange Insert(Track track, Clip clip) =>
        new(track, track.Clips, Sorted(track.Clips.Append(clip)));

    private static ImmutableArray<Clip> Sorted(IEnumerable<Clip> clips) => [.. clips.OrderBy(c => c.Start)];
}
