using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Playback;

public sealed record PreviewClip(Guid ClipId, MediaTime Start, MediaTime SourceIn, MediaTime Duration, string Path, MediaKind Kind)
{
    /// <summary>Length of the file, so a transition never reads past it; null when it is a still or unknown.</summary>
    public MediaTime? SourceLength { get; init; }

    /// <summary>What a title clip shows and how it fades in and out; null for every other clip.</summary>
    public TitleSettings? Title { get; init; }

    public MediaTime FadeIn { get; init; }

    public MediaTime FadeOut { get; init; }

    public double Speed { get; init; } = 1;

    public ClipColor? Color { get; init; }

    public bool Frozen { get; init; }

    public MediaTime End => Start + Duration;

    /// <summary>The moment of the file that is seen at a moment of the timeline.</summary>
    public MediaTime SourceAt(MediaTime time) => Frozen ? SourceIn : SourceIn + (time - Start).Scaled(Speed);

    public bool Contains(MediaTime time) => time >= Start && time < End;
}

/// <summary>A transition between two clips of a track, or a fade of one of them. See <see cref="AppliedTransition"/>.</summary>
public sealed record PreviewTransition(
    TransitionKind Kind, MediaTime Start, MediaTime Cut, MediaTime End, PreviewClip? Outgoing, PreviewClip? Incoming);

/// <summary>
/// An immutable copy of what the player needs from the document, built on the UI thread so the render thread
/// never reads collections that are being edited.
/// </summary>
public sealed class PreviewTimeline
{
    private readonly IReadOnlyList<IReadOnlyList<PreviewClip>> _videoTracksBottomToTop;

    public PreviewTimeline(int width, int height, FrameRate frameRate, IReadOnlyList<IReadOnlyList<PreviewClip>> videoTracksBottomToTop, MediaTime duration)
    {
        Width = width;
        Height = height;
        FrameRate = frameRate;
        _videoTracksBottomToTop = videoTracksBottomToTop;
        Duration = duration;
    }

    public static PreviewTimeline Empty { get; } = new(1920, 1080, FrameRate.Fps30, [], MediaTime.Zero);

    public int Width { get; }

    public int Height { get; }

    public FrameRate FrameRate { get; }

    public MediaTime Duration { get; }

    public IReadOnlyList<PreviewTransition> Transitions { get; init; } = [];

    public IEnumerable<PreviewClip> Clips => _videoTracksBottomToTop.SelectMany(t => t);

    public static PreviewTimeline From(VideoDocument document)
    {
        var settings = document.Settings;
        var tracks = new List<IReadOnlyList<PreviewClip>>();
        var transitions = new List<PreviewTransition>();
        foreach (var track in document.Tracks.Where(t => t.Kind == TrackKind.Video))
        {
            var clips = track.Clips.Select(c => ToPreview(document, c)).OfType<PreviewClip>().ToList();
            tracks.Add(clips);
            var byId = clips.ToDictionary(c => c.ClipId);
            foreach (var t in Core.Timeline.Transitions.On(track, settings.FrameRate))
            {
                transitions.Add(new PreviewTransition(
                    t.Kind, t.Start, t.Cut, t.End,
                    t.Outgoing is { } a ? byId.GetValueOrDefault(a.Id) : null,
                    t.Incoming is { } b ? byId.GetValueOrDefault(b.Id) : null));
            }
        }

        return new PreviewTimeline(settings.Width, settings.Height, settings.FrameRate, tracks, document.Duration) { Transitions = transitions };
    }

    /// <summary>The transition under way at <paramref name="time"/> on the clip that shows then, or null.</summary>
    public PreviewTransition? TransitionAt(MediaTime time, PreviewClip clip) =>
        Transitions.FirstOrDefault(t => time >= t.Start && time < t.End && (t.Outgoing == clip || t.Incoming == clip));

    /// <summary>The topmost video clip showing at <paramref name="time"/>, or null (black). Titles are overlays, not the base picture.</summary>
    public PreviewClip? ClipAt(MediaTime time)
    {
        for (var i = _videoTracksBottomToTop.Count - 1; i >= 0; i--)
        {
            foreach (var clip in _videoTracksBottomToTop[i])
            {
                if (clip.Kind != MediaKind.Title && clip.Contains(time))
                {
                    return clip;
                }
            }
        }

        return null;
    }

    /// <summary>The title clips showing at <paramref name="time"/>, from the bottom video track to the top one.</summary>
    public IReadOnlyList<PreviewClip> TitlesAt(MediaTime time)
    {
        List<PreviewClip>? titles = null;
        foreach (var track in _videoTracksBottomToTop)
        {
            foreach (var clip in track)
            {
                if (clip.Kind == MediaKind.Title && clip.Contains(time))
                {
                    (titles ??= []).Add(clip);
                }
            }
        }

        return titles ?? (IReadOnlyList<PreviewClip>)[];
    }

    private static PreviewClip? ToPreview(VideoDocument document, Clip clip) =>
        document.FindMedia(clip.MediaId) is { } media
            ? new PreviewClip(clip.Id, clip.Start, clip.SourceIn, clip.Duration, media.Path, media.Kind)
            {
                SourceLength = media.SourceLength,
                Speed = clip.Speed,
                Color = clip.Color,
                Frozen = clip.Frozen,
                Title = clip.Title,
                FadeIn = clip.FadeIn,
                FadeOut = clip.FadeOut,
            }
            : null;
}
