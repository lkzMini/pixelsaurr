using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;

namespace Lienzo.Media.Playback;

public sealed record PreviewClip(Guid ClipId, MediaTime Start, MediaTime SourceIn, MediaTime Duration, string Path, MediaKind Kind)
{
    public MediaTime End => Start + Duration;

    public bool Contains(MediaTime time) => time >= Start && time < End;
}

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

    public static PreviewTimeline From(VideoDocument document)
    {
        var tracks = document.Tracks
            .Where(t => t.Kind == TrackKind.Video)
            .Select(t => (IReadOnlyList<PreviewClip>)[.. t.Clips.Select(c => ToPreview(document, c)).OfType<PreviewClip>()])
            .ToList();
        var settings = document.Settings;
        return new PreviewTimeline(settings.Width, settings.Height, settings.FrameRate, tracks, document.Duration);
    }

    /// <summary>The topmost video clip showing at <paramref name="time"/>, or null (black).</summary>
    public PreviewClip? ClipAt(MediaTime time)
    {
        for (var i = _videoTracksBottomToTop.Count - 1; i >= 0; i--)
        {
            foreach (var clip in _videoTracksBottomToTop[i])
            {
                if (clip.Contains(time))
                {
                    return clip;
                }
            }
        }

        return null;
    }

    private static PreviewClip? ToPreview(VideoDocument document, Clip clip) =>
        document.FindMedia(clip.MediaId) is { } media
            ? new PreviewClip(clip.Id, clip.Start, clip.SourceIn, clip.Duration, media.Path, media.Kind)
            : null;
}
