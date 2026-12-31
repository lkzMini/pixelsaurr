using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Playback;

/// <summary>
/// Makes the picture of the timeline at a moment: the clip that shows, or two of them in a transition. The viewer and the
/// export both use it, which is what makes the exported video look like the preview. One thread at a time.
/// </summary>
/// <param name="enlarge">Pictures smaller than the output are scaled up to fill it; the viewer does that on screen instead.</param>
public sealed class FrameComposer(IMediaBackend backend, IStillImageLoader? stills, long cacheBytes, bool enlarge = false) : IDisposable
{
    private const int MaxOpenDecoders = 4;

    private readonly IMediaBackend _backend = backend;
    private readonly IStillImageLoader? _stills = stills;
    private readonly FrameCache _cache = new(cacheBytes);
    private readonly List<OpenDecoder> _decoders = [];
    private readonly TitleRenderer _titles = new();
    private bool _hardware;

    /// <summary>Some file was decoded by the graphics card.</summary>
    public bool UsedHardware { get; private set; }

    public int CachedFrames => _cache.Count;

    public long CachedBytes => _cache.Bytes;

    /// <summary>Closes the files and forgets the frames, for a new size or way of decoding.</summary>
    public void Reset(bool preferHardware)
    {
        _hardware = preferHardware;
        CloseDecoders();
        _cache.Clear();
        _titles.Clear();
    }

    /// <summary>
    /// The finished picture of the timeline at a moment: the clip that shows (or two in a transition) with the titles
    /// over it. Null when there is nothing at all. This is the one path the viewer and the export both use.
    /// </summary>
    public VideoFrame? FrameAt(PreviewTimeline timeline, MediaTime time, int width, int height, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var clip = timeline.ClipAt(time);
        var titles = timeline.TitlesAt(time);
        if (clip is null && titles.Count == 0)
        {
            return null;
        }

        if (clip is null)
        {
            var blank = FrameBlend.Black(width, height);
            _titles.Draw(blank, width, height, timeline, titles, time);
            return new VideoFrame(width, height, width * 4, blank, time);
        }

        var picture = FrameAt(timeline, clip, time, width, height, token);
        if (titles.Count == 0)
        {
            return picture;
        }

        var pixels = picture.Width == width && picture.Height == height && picture.Stride == width * 4
            ? picture.Pixels.AsSpan(0, width * height * 4).ToArray()
            : FrameBlend.OnCanvas(FrameBlend.Fit(picture, width, height), width, height);
        _titles.Draw(pixels, width, height, timeline, titles, time);
        return new VideoFrame(width, height, width * 4, pixels, time);
    }

    /// <summary>What <paramref name="clip"/>, the one showing at <paramref name="time"/>, looks like then. It may be smaller than the box, with its own shape.</summary>
    /// <exception cref="MediaException">The file cannot be read.</exception>
    public VideoFrame FrameAt(PreviewTimeline timeline, PreviewClip clip, MediaTime time, int width, int height, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(clip);
        return timeline.TransitionAt(time, clip) is { } transition
            ? Compose(timeline, transition, time, width, height, token)
            : LoadFrame(clip, clip.SourceAt(time), width, height, null, token).Frame;
    }

    public void Dispose()
    {
        CloseDecoders();
        _titles.Dispose();
    }

    private VideoFrame Compose(PreviewTimeline timeline, PreviewTransition transition, MediaTime time, int width, int height, CancellationToken token)
    {
        var frame = timeline.FrameRate.FrameDuration;
        if (transition.Kind == TransitionKind.CrossDissolve && transition.Outgoing is { } from && transition.Incoming is { } to)
        {
            var (first, used) = LoadFrame(from, SourceTime(from, time, frame), width, height, null, token);
            var second = LoadFrame(to, SourceTime(to, time, frame), width, height, used, token).Frame;
            var mix = (time - transition.Start + frame).Ticks / (double)(transition.End - transition.Start + frame).Ticks;
            return FrameBlend.Dissolve(first, second, mix, width, height, time);
        }

        // A fade: the outgoing clip reaches the colour on the last frame before the cut, the incoming one starts from it.
        var leaving = time < transition.Cut;
        var clip = (leaving ? transition.Outgoing : transition.Incoming)!;
        var picture = LoadFrame(clip, SourceTime(clip, time, frame), width, height, null, token).Frame;
        var amount = leaving
            ? (time - transition.Start + frame).Ticks / (double)(transition.Cut - transition.Start).Ticks
            : 1 - (time - transition.Cut).Ticks / (double)(transition.End - transition.Cut).Ticks;
        return FrameBlend.Fade(picture, transition.Kind == TransitionKind.FadeWhite, amount, width, height, time);
    }

    /// <summary>Where to read the file: a dissolve reaches beyond the clip, and holds the first or last picture there is.</summary>
    private static MediaTime SourceTime(PreviewClip clip, MediaTime time, MediaTime frame)
    {
        var source = MediaTime.Max(clip.SourceAt(time), MediaTime.Zero);
        return clip.SourceLength is { } length ? MediaTime.Min(source, MediaTime.Max(length - frame, MediaTime.Zero)) : source;
    }

    private (VideoFrame Frame, IVideoDecoder? Decoder) LoadFrame(
        PreviewClip clip, MediaTime source, int width, int height, IVideoDecoder? avoid, CancellationToken token)
    {
        var (frame, decoder) = Decode(clip, source, width, height, avoid, token);
        return (clip.Color is { } color ? FrameColor.Apply(frame, color) : frame, decoder);
    }

    private (VideoFrame Frame, IVideoDecoder? Decoder) Decode(
        PreviewClip clip, MediaTime source, int width, int height, IVideoDecoder? avoid, CancellationToken token)
    {
        if (clip.Kind == MediaKind.Image)
        {
            var stillKey = new FrameKey(clip.Path, 0, width, height);
            if (_cache.TryGet(stillKey, out var still))
            {
                return (still, null);
            }

            var loader = _stills ?? throw new MediaException(MediaError.UnsupportedFormat, clip.Path);
            var loaded = loader.Load(clip.Path, width, height).Frame;
            if (enlarge)
            {
                loaded = FrameBlend.Fit(loaded, width, height);
            }

            _cache.Add(stillKey, loaded);
            return (loaded, null);
        }

        var key = new FrameKey(clip.Path, source.Ticks, width, height);
        if (_cache.TryGet(key, out var cached))
        {
            return (cached, null);
        }

        var decoder = DecoderFor(clip.Path, width, height, source, avoid);
        var frame = decoder.FrameAt(source, token)
            ?? throw new MediaException(MediaError.DecodeFailed, $"no frame at {source}");
        _cache.Add(key, frame);
        UsedHardware |= decoder.IsHardwareAccelerated;

        return (frame, decoder);
    }

    /// <summary>
    /// The open decoder of the file that is closest to the wanted time. A dissolve between two parts of one file needs a
    /// second one (<paramref name="avoid"/> is taken), or it would seek back and forth on every frame.
    /// </summary>
    private IVideoDecoder DecoderFor(string path, int width, int height, MediaTime source, IVideoDecoder? avoid)
    {
        var key = $"{path}|{width}x{height}";
        var entry = _decoders
            .Where(d => d.Key == key && d.Decoder != avoid)
            .MinBy(d => Math.Abs((d.Position - source).Ticks));
        if (entry is null)
        {
            entry = new OpenDecoder(key, _backend.OpenVideo(path, new VideoDecodeOptions(width, height, _hardware) { Enlarge = enlarge }));
        }
        else
        {
            _decoders.Remove(entry);
        }

        entry.Position = source;
        _decoders.Add(entry);
        while (_decoders.Count > MaxOpenDecoders)
        {
            _decoders[0].Decoder.Dispose();
            _decoders.RemoveAt(0);
        }

        return entry.Decoder;
    }

    private void CloseDecoders()
    {
        foreach (var entry in _decoders)
        {
            entry.Decoder.Dispose();
        }

        _decoders.Clear();
    }

    private sealed class OpenDecoder(string key, IVideoDecoder decoder)
    {
        public string Key { get; } = key;

        public IVideoDecoder Decoder { get; } = decoder;

        public MediaTime Position { get; set; }
    }
}
