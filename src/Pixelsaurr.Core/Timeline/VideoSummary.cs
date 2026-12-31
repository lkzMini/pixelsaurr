using System.Collections.Immutable;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Timeline;

/// <summary>
/// A copy of a project without some stretches, with a short cross dissolve or sound fade at every join so that the cuts
/// are not noticed. The project it is made from is not touched.
/// </summary>
public static class VideoSummary
{
    public static readonly MediaTime Dissolve = MediaTime.FromSeconds(0.2);

    private static readonly MediaTime SoundFade = MediaTime.FromSeconds(0.08);

    public static VideoDocument Create(VideoDocument original, IReadOnlyList<TimeRange> ranges, IReadOnlyCollection<Guid> voiceTracks, string title)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(ranges);
        var copy = Copy(original, title);
        var frames = copy.Settings.FrameRate;
        var cuts = TimelineEditor.Merge(frames, ranges);
        new TimelineEditCommand(copy, TimelineEditor.CutRanges(copy, cuts, voiceTracks), string.Empty).Execute();
        var joins = cuts.Select(c => TimelineEditor.AfterCuts(c.Start, cuts)).Where(t => t > MediaTime.Zero).ToHashSet();

        foreach (var track in copy.Tracks.Where(t => t.Kind == TrackKind.Video))
        {
            foreach (var id in JoinedClips(track, joins).Where(p => p.After.Title is null && p.After.TransitionIn is null).Select(p => p.After.Id).ToList())
            {
                new TimelineEditCommand(copy, Transitions.Set(copy, id, TransitionEdge.In, new Transition(TransitionKind.CrossDissolve, Dissolve)), string.Empty)
                    .Execute();
            }
        }

        // Sound linked to a picture that dissolves fades with it; the rest gets a short fade on each side of the join.
        foreach (var track in copy.Tracks.Where(t => t.Kind == TrackKind.Audio))
        {
            var clips = track.Clips;
            foreach (var (before, after) in JoinedClips(track, joins).ToList())
            {
                if (after.LinkedClipId is { } picture && copy.FindClip(picture)?.Clip.TransitionIn is not null)
                {
                    continue;
                }

                var first = clips.IndexOf(clips.First(c => c.Id == before.Id));
                clips = clips.SetItem(first, clips[first] with { FadeOut = MediaTime.Max(clips[first].FadeOut, Fade(before)) });
                clips = clips.SetItem(first + 1, clips[first + 1] with { FadeIn = MediaTime.Max(clips[first + 1].FadeIn, Fade(after)) });
            }

            track.Clips = clips;
        }

        return copy;

        static MediaTime Fade(Clip clip) => MediaTime.Min(SoundFade, new MediaTime(clip.Duration.Ticks / 2));
    }

    private static IEnumerable<(Clip Before, Clip After)> JoinedClips(Track track, HashSet<MediaTime> joins)
    {
        var clips = track.Clips;
        for (var i = 1; i < clips.Length; i++)
        {
            if (joins.Contains(clips[i].Start) && clips[i - 1].End == clips[i].Start)
            {
                yield return (clips[i - 1], clips[i]);
            }
        }
    }

    private static VideoDocument Copy(VideoDocument original, string title)
    {
        var copy = new VideoDocument(title, original.Settings) { VoiceTrackId = original.VoiceTrackId };
        foreach (var media in original.Media)
        {
            copy.Media.Add(new MediaReference(media.Kind, media.Path, media.IsEmbedded, media.Properties) { Id = media.Id });
        }

        foreach (var track in original.Tracks)
        {
            copy.Tracks.Add(new Track(track.Kind, track.Name)
            {
                Id = track.Id,
                IsSubtitles = track.IsSubtitles,
                IsMuted = track.IsMuted,
                IsSolo = track.IsSolo,
                Volume = track.Volume,
                Enhancement = track.Enhancement,
                Ducks = track.Ducks,
                DuckDecibels = track.DuckDecibels,
                Clips = track.Clips,
            });
        }

        copy.Markers = original.Markers;
        return copy;
    }
}
