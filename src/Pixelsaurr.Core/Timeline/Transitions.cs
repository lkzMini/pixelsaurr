using System.Collections.Immutable;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Core.Timeline;

public enum TransitionKind
{
    CrossDissolve,
    FadeBlack,
    FadeWhite,
}

/// <summary>A transition as stored on a clip: what was asked for. What plays is an <see cref="AppliedTransition"/>.</summary>
public sealed record Transition(TransitionKind Kind, MediaTime Duration);

public enum TransitionEdge
{
    /// <summary>At the clip's start: the cut with the clip before it when they touch, otherwise a fade in.</summary>
    In,

    /// <summary>At the clip's end, when no clip touches it there: a fade out.</summary>
    Out,
}

/// <summary>
/// A transition as it plays, from <paramref name="Start"/> to <paramref name="End"/> around the edge at <paramref name="Cut"/>.
/// <paramref name="Outgoing"/> and <paramref name="Incoming"/> are both set on a cut.
/// </summary>
public sealed record AppliedTransition(
    Guid ClipId,
    TransitionEdge Edge,
    TransitionKind Kind,
    MediaTime Start,
    MediaTime Cut,
    MediaTime End,
    Clip? Outgoing,
    Clip? Incoming,
    MediaTime Requested,
    MediaTime MaxDuration)
{
    public MediaTime Duration => End - Start;

    public bool IsCut => Outgoing is not null && Incoming is not null;
}

/// <summary>
/// Rules for the transitions of a video track. A cut's transition is stored on the clip that starts there, is centred on
/// the cut and can take at most the length of each clip that the clip's other end leaves free. A cross dissolve needs two
/// clips that touch; the fades also work on a free edge.
/// </summary>
public static class Transitions
{
    public static readonly MediaTime DefaultDuration = MediaTime.FromSeconds(0.5);

    /// <summary>The transitions that play on <paramref name="track"/>, in timeline order.</summary>
    public static IReadOnlyList<AppliedTransition> On(Track track, FrameRate rate)
    {
        ArgumentNullException.ThrowIfNull(track);
        return track.Kind == TrackKind.Video ? On(track.Clips, rate) : [];
    }

    public static IReadOnlyList<AppliedTransition> On(ImmutableArray<Clip> clips, FrameRate rate)
    {
        var result = new List<AppliedTransition>();
        for (var i = 0; i < clips.Length; i++)
        {
            var clip = clips[i];
            if (clip.Title is not null)
            {
                continue;
            }

            var previous = i > 0 && clips[i - 1].Title is null && clips[i - 1].End == clip.Start ? clips[i - 1] : null;
            var next = i + 1 < clips.Length && clips[i + 1].Title is null && clips[i + 1].Start == clip.End ? clips[i + 1] : null;
            if (clip.TransitionIn is { } into && Apply(clips, i, TransitionEdge.In, into, previous, rate) is { } start)
            {
                result.Add(start);
            }

            // A fade out is hidden when the next clip brings its own transition for that cut.
            if (next?.TransitionIn is null && clip.TransitionOut is { } outOf && Apply(clips, i, TransitionEdge.Out, outOf, null, rate) is { } end)
            {
                result.Add(end);
            }
        }

        return result;
    }

    /// <summary>The longest a transition of <paramref name="kind"/> can be there; zero when it cannot be placed at all.</summary>
    public static MediaTime MaxDuration(Track track, Guid clipId, TransitionEdge edge, TransitionKind kind, FrameRate rate)
    {
        ArgumentNullException.ThrowIfNull(track);
        var (clips, index, side) = Locate(track.Clips, clipId, edge);
        if (index < 0 || clips[index].Title is not null)
        {
            return MediaTime.Zero;
        }

        var previous = side == TransitionEdge.In && index > 0 && clips[index - 1].Title is null && clips[index - 1].End == clips[index].Start ? clips[index - 1] : null;
        var probe = new Transition(kind, rate.FrameDuration);
        return Apply(clips, index, side, probe, previous, rate)?.MaxDuration ?? MediaTime.Zero;
    }

    /// <summary>
    /// Puts, replaces or (with null) removes the transition at an edge of a video clip. A duration that does not fit is
    /// cut down to the longest that does. The edge can be given from either side of a cut.
    /// </summary>
    public static TimelineEdit Set(VideoDocument document, Guid clipId, TransitionEdge edge, Transition? transition)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.FindClip(clipId) is not { Track: { Kind: TrackKind.Video } track })
        {
            return new TimelineEdit([]);
        }

        var rate = document.Settings.FrameRate;
        var (clips, index, side) = Locate(track.Clips, clipId, edge);
        var target = clips[index];
        if (target.Title is not null)
        {
            return new TimelineEdit([]);
        }

        if (transition is not null)
        {
            var max = MaxDuration(track, target.Id, side, transition.Kind, rate);
            if (max <= MediaTime.Zero)
            {
                return new TimelineEdit([]);
            }

            var duration = MediaTime.Clamp(rate.SnapToFrame(transition.Duration), rate.FrameDuration, max);
            transition = transition with { Duration = duration };
        }

        var after = clips.SetItem(index, side == TransitionEdge.In ? target with { TransitionIn = transition } : target with { TransitionOut = transition });
        if (side == TransitionEdge.In && index > 0 && clips[index - 1].End == target.Start)
        {
            after = after.SetItem(index - 1, clips[index - 1] with { TransitionOut = null });
        }

        return after.SequenceEqual(clips)
            ? new TimelineEdit([])
            : new TimelineEdit([new TrackChange(track, clips, after)]) { ResultingClipIds = [target.Id] };
    }

    /// <summary>The clip and edge that hold the transition of an edge: a cut belongs to the clip after it.</summary>
    public static (Guid ClipId, TransitionEdge Edge) Owner(Track track, Guid clipId, TransitionEdge edge)
    {
        ArgumentNullException.ThrowIfNull(track);
        var (clips, index, side) = Locate(track.Clips, clipId, edge);
        return index < 0 ? (clipId, edge) : (clips[index].Id, side);
    }

    /// <summary>Drops the cross dissolves that an edit left without a clip to dissolve from.</summary>
    public static ImmutableArray<Clip> Normalize(ImmutableArray<Clip> clips)
    {
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i].Title is not null)
            {
                if (clips[i].TransitionIn is not null || clips[i].TransitionOut is not null)
                {
                    clips = clips.SetItem(i, clips[i] with { TransitionIn = null, TransitionOut = null });
                }
            }
            else if (clips[i].TransitionIn is { Kind: TransitionKind.CrossDissolve } && (i == 0 || clips[i - 1].Title is not null || clips[i - 1].End != clips[i].Start))
            {
                clips = clips.SetItem(i, clips[i] with { TransitionIn = null });
            }
        }

        return clips;
    }

    private static (ImmutableArray<Clip> Clips, int Index, TransitionEdge Edge) Locate(ImmutableArray<Clip> clips, Guid clipId, TransitionEdge edge)
    {
        var index = -1;
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i].Id == clipId)
            {
                index = i;
                break;
            }
        }

        return index >= 0 && edge == TransitionEdge.Out && index + 1 < clips.Length && clips[index + 1].Title is null && clips[index + 1].Start == clips[index].End
            ? (clips, index + 1, TransitionEdge.In)
            : (clips, index, edge);
    }

    private static AppliedTransition? Apply(
        ImmutableArray<Clip> clips, int index, TransitionEdge edge, Transition transition, Clip? previous, FrameRate rate)
    {
        var clip = clips[index];
        if (transition.Kind == TransitionKind.CrossDissolve && (edge == TransitionEdge.Out || previous is null))
        {
            return null;
        }

        var startFrame = rate.TimeToFrame(clip.Start);
        var endFrame = rate.TimeToFrame(clip.End);
        var cutFrame = edge == TransitionEdge.In ? startFrame : endFrame;
        long maximum;
        if (edge == TransitionEdge.Out)
        {
            maximum = Room(clips, index, TransitionEdge.Out, rate);
        }
        else if (previous is null)
        {
            maximum = Room(clips, index, TransitionEdge.In, rate);
        }
        else
        {
            maximum = 2 * Math.Min(Room(clips, index, TransitionEdge.In, rate), Room(clips, index - 1, TransitionEdge.Out, rate));
        }

        var frames = Math.Min(rate.TimeToFrame(rate.SnapToFrame(transition.Duration)), maximum);
        if (frames <= 0)
        {
            return null;
        }

        var before = edge == TransitionEdge.Out ? frames : previous is null ? 0 : frames / 2;
        return new AppliedTransition(
            clip.Id,
            edge,
            transition.Kind,
            rate.FrameToTime(cutFrame - before),
            rate.FrameToTime(cutFrame),
            rate.FrameToTime(cutFrame - before + frames),
            edge == TransitionEdge.Out ? clip : previous,
            edge == TransitionEdge.In ? clip : null,
            transition.Duration,
            rate.FrameToTime(maximum));
    }

    /// <summary>Frames of a clip that a transition on one side may take: whatever the other side leaves, or half.</summary>
    private static long Room(ImmutableArray<Clip> clips, int index, TransitionEdge side, FrameRate rate)
    {
        var clip = clips[index];
        var length = rate.TimeToFrame(clip.End) - rate.TimeToFrame(clip.Start);
        Transition? other;
        var share = 1.0;
        if (side == TransitionEdge.In)
        {
            var next = index + 1 < clips.Length && clips[index + 1].Start == clip.End ? clips[index + 1] : null;
            other = next?.TransitionIn ?? clip.TransitionOut;
            share = next?.TransitionIn is null ? 1.0 : 0.5;
        }
        else
        {
            var previous = index > 0 && clips[index - 1].End == clip.Start;
            other = clip.TransitionIn;
            share = previous ? 0.5 : 1.0;
        }

        var taken = other is null ? 0 : (long)Math.Ceiling(rate.TimeToFrame(rate.SnapToFrame(other.Duration)) * share);
        return length - Math.Min(taken, length / 2);
    }
}
