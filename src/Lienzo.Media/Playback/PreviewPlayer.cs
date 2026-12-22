using System.Diagnostics;
using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;

namespace Lienzo.Media.Playback;

/// <summary>What the viewer shows at a timeline time. <see cref="Frame"/> is null for black (no clip) or when <see cref="Problem"/> says why not.</summary>
public sealed record PreviewFrame(MediaTime Time, VideoFrame? Frame, int ProjectWidth, int ProjectHeight, MediaError? Problem = null, string? ProblemFile = null);

public sealed record PlaybackStats(long FramesShown, long FramesDropped, double AverageDecodeMilliseconds, double WorstDecodeMilliseconds, bool Hardware);

/// <summary>
/// Plays the timeline preview on its own thread, following an <see cref="IPlaybackClock"/>. Scrubbing is "latest wins":
/// a new seek cancels the decode in progress. Playback shows the frame the clock asks for and drops frames when decoding
/// cannot keep up (counted in <see cref="Stats"/>).
/// </summary>
public sealed class PreviewPlayer : IDisposable
{
    private const int MaxOpenDecoders = 4;

    private readonly IMediaBackend _backend;
    private readonly IStillImageLoader? _stills;
    private readonly Action<string>? _log;
    private readonly IPlaybackClock _clock;
    private readonly FrameCache _cache;
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly List<OpenDecoder> _decoders = [];

    private PreviewTimeline _timeline = PreviewTimeline.Empty;
    private int _scaleDivisor = 1;
    private bool _hardware;
    private MediaTime _position;
    private MediaTime? _pendingSeek;
    private bool _playing;
    private bool _disposed;
    private bool _settingsChanged;
    private CancellationTokenSource _renderCancellation = new();
    private long _lastFrame = -1;
    private long _shown;
    private long _dropped;
    private double _decodeTotalMs;
    private double _decodeWorstMs;
    private long _decodeCount;
    private bool _anyHardware;

    public PreviewPlayer(IMediaBackend backend, IStillImageLoader? stills = null, IPlaybackClock? clock = null, long cacheBytes = 160L << 20, Action<string>? log = null)
    {
        _backend = backend;
        _stills = stills;
        _log = log;
        _clock = clock ?? new SystemPlaybackClock();
        _cache = new FrameCache(cacheBytes);
        _thread = new Thread(Run) { IsBackground = true, Name = "Lienzo preview" };
        _thread.Start();
    }

    /// <summary>Raised on the render thread; the handler must be quick and copy what it keeps.</summary>
    public event EventHandler<PreviewFrame>? FrameReady;

    /// <summary>Raised on the render thread when playback reaches the end of the timeline (or the start, going backwards).</summary>
    public event EventHandler? PlaybackEnded;

    public bool IsPlaying
    {
        get
        {
            lock (_gate)
            {
                return _playing;
            }
        }
    }

    public int Speed => _clock.Speed;

    /// <summary>Playhead: the clock while playing, the last seek otherwise.</summary>
    public MediaTime Position
    {
        get
        {
            lock (_gate)
            {
                return _playing ? ClampPosition(_clock.Position) : _position;
            }
        }
    }

    public PlaybackStats Stats
    {
        get
        {
            lock (_gate)
            {
                return new PlaybackStats(
                    _shown, _dropped, _decodeCount == 0 ? 0 : _decodeTotalMs / _decodeCount, _decodeWorstMs, _anyHardware);
            }
        }
    }

    public int CachedFrames => _cache.Count;

    public long CachedBytes => _cache.Bytes;

    public void ResetStats()
    {
        lock (_gate)
        {
            _shown = 0;
            _dropped = 0;
            _decodeTotalMs = 0;
            _decodeWorstMs = 0;
            _decodeCount = 0;
        }
    }

    public void SetTimeline(PreviewTimeline timeline)
    {
        lock (_gate)
        {
            _timeline = timeline;
            _position = ClampPosition(_position);
            if (!_playing)
            {
                RequestFrameAt(_position);
            }
        }
    }

    /// <summary>Preview size: 1 = full project resolution, 2 = half, 4 = quarter. Takes effect on the next frame.</summary>
    public void SetResolution(int divisor, bool preferHardware)
    {
        lock (_gate)
        {
            if (_scaleDivisor == divisor && _hardware == preferHardware)
            {
                return;
            }

            _scaleDivisor = Math.Max(1, divisor);
            _hardware = preferHardware;
            _settingsChanged = true;
            if (!_playing)
            {
                RequestFrameAt(_position);
            }
            else
            {
                _renderCancellation.Cancel();
                _wake.Set();
            }
        }
    }

    public void Seek(MediaTime position)
    {
        lock (_gate)
        {
            position = ClampPosition(position);
            _position = position;
            if (_playing)
            {
                _clock.Seek(position);
            }

            RequestFrameAt(position);
        }
    }

    public void Play(int speed = 1)
    {
        lock (_gate)
        {
            var from = ClampPosition(_clock.IsRunning ? _clock.Position : _position);
            if (speed > 0 && from >= _timeline.Duration)
            {
                from = MediaTime.Zero;
            }

            _clock.Start(from, speed);
            _playing = true;
            _lastFrame = -1;
        }

        _wake.Set();
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (!_playing)
            {
                return;
            }

            _playing = false;
            _clock.Pause();
            _position = ClampPosition(_clock.Position);
            _renderCancellation.Cancel();
        }

        _wake.Set();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _renderCancellation.Cancel();
        }

        _wake.Set();
        _thread.Join();
        CloseDecoders();
        _renderCancellation.Dispose();
        _wake.Dispose();
    }

    private MediaTime ClampPosition(MediaTime position) =>
        MediaTime.Clamp(position, MediaTime.Zero, MediaTime.Max(_timeline.Duration - _timeline.FrameRate.FrameDuration, MediaTime.Zero));

    private void RequestFrameAt(MediaTime position)
    {
        _pendingSeek = position;
        _renderCancellation.Cancel();
        _wake.Set();
    }

    private void Run()
    {
        using var timer = new TimerResolution();
        while (true)
        {
            MediaTime? seek;
            bool playing;
            PreviewTimeline timeline;
            CancellationToken token;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (_settingsChanged)
                {
                    _settingsChanged = false;
                    CloseDecoders();
                    _cache.Clear();
                    _pendingSeek ??= _playing ? null : _position;
                }

                if (_renderCancellation.IsCancellationRequested)
                {
                    _renderCancellation.Dispose();
                    _renderCancellation = new CancellationTokenSource();
                }

                seek = _pendingSeek;
                _pendingSeek = null;
                playing = _playing;
                timeline = _timeline;
                token = _renderCancellation.Token;
            }

            timer.Request(playing);

            try
            {
                if (seek is { } time)
                {
                    Render(timeline, time, countStats: false, token);
                    lock (_gate)
                    {
                        _lastFrame = playing ? timeline.FrameRate.TimeToFrame(time) : -1;
                    }
                }
                else if (playing)
                {
                    PlayStep(timeline, token);
                }
                else
                {
                    _wake.WaitOne();
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private void PlayStep(PreviewTimeline timeline, CancellationToken token)
    {
        var now = _clock.Position;
        var speed = _clock.Speed;
        var atEnd = speed > 0 ? now >= timeline.Duration : now <= MediaTime.Zero;
        if (atEnd)
        {
            lock (_gate)
            {
                _playing = false;
                _clock.Pause();
                _position = ClampPosition(speed > 0 ? timeline.Duration : MediaTime.Zero);
                _pendingSeek = _position;
            }

            PlaybackEnded?.Invoke(this, EventArgs.Empty);
            return;
        }

        var rate = timeline.FrameRate;
        var frame = rate.TimeToFrame(MediaTime.Max(now, MediaTime.Zero));
        if (frame == _lastFrame)
        {
            var boundary = rate.FrameToTime(speed > 0 ? frame + 1 : frame);
            var remaining = Math.Abs((boundary - now).Ticks) / Math.Abs(speed);
            var milliseconds = (int)Math.Clamp(remaining * 1000 / MediaTime.TicksPerSecond, 0, 20);
            if (milliseconds > 0)
            {
                _wake.WaitOne(milliseconds);
            }

            return;
        }

        if (_lastFrame >= 0 && Math.Abs(speed) == 1 && Math.Abs(frame - _lastFrame) > 1)
        {
            lock (_gate)
            {
                _dropped += Math.Abs(frame - _lastFrame) - 1;
            }
        }

        _lastFrame = frame;
        Render(timeline, rate.FrameToTime(frame), countStats: true, token);
    }

    private void Render(PreviewTimeline timeline, MediaTime time, bool countStats, CancellationToken token)
    {
        var width = Math.Max(2, timeline.Width / _scaleDivisor);
        var height = Math.Max(2, timeline.Height / _scaleDivisor);
        PreviewFrame result;
        var clip = timeline.ClipAt(time);
        var transition = clip is null ? null : timeline.TransitionAt(time, clip);
        var started = Stopwatch.GetTimestamp();
        if (clip is null)
        {
            result = new PreviewFrame(time, null, timeline.Width, timeline.Height);
        }
        else
        {
            try
            {
                var frame = transition is null
                    ? LoadFrame(clip, clip.SourceIn + (time - clip.Start), width, height, null, token).Frame
                    : Compose(timeline, transition, time, width, height, token);
                result = new PreviewFrame(time, frame, timeline.Width, timeline.Height);
            }
            catch (MediaException ex)
            {
                result = new PreviewFrame(time, null, timeline.Width, timeline.Height, ex.Error, clip.Path);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // On this thread anything left uncaught would close the app with the user's work in it.
                _log?.Invoke($"Preview of {clip.Path} at {time}: {ex}");
                result = new PreviewFrame(time, null, timeline.Width, timeline.Height, MediaError.DecodeFailed, clip.Path);
            }
        }

        token.ThrowIfCancellationRequested();
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        lock (_gate)
        {
            if (countStats)
            {
                _shown++;
                _decodeTotalMs += elapsed;
                _decodeCount++;
                _decodeWorstMs = Math.Max(_decodeWorstMs, elapsed);
            }
        }

        FrameReady?.Invoke(this, result);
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
        var source = MediaTime.Max(clip.SourceIn + (time - clip.Start), MediaTime.Zero);
        return clip.SourceLength is { } length ? MediaTime.Min(source, MediaTime.Max(length - frame, MediaTime.Zero)) : source;
    }

    private (VideoFrame Frame, IVideoDecoder? Decoder) LoadFrame(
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
        lock (_gate)
        {
            _anyHardware |= decoder.IsHardwareAccelerated;
        }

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
            entry = new OpenDecoder(key, _backend.OpenVideo(path, new VideoDecodeOptions(width, height, _hardware)));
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
