using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Playback;

/// <summary>
/// Master clock for preview playback (docs/DECISIONS.md D-025). With audio clips and speed 1× or 2× it streams
/// <see cref="AudioMixer"/> blocks to an <see cref="IAudioOutput"/> on its own thread and derives the timeline position
/// from the sample offset reported by the device. Without audio clips, at other speeds, or if the output cannot be
/// opened or is unplugged, it falls back to <see cref="SystemPlaybackClock"/> (audio silent) until the next start.
/// </summary>
public sealed class AudioPlaybackClock : IPlaybackClock, IDisposable
{
    public const int BufferFrames = 1024;
    public const int BufferCount = 4;
    public const int PollIntervalMilliseconds = 5;

    private readonly IMediaBackend _backend;
    private readonly Func<IAudioOutput> _outputFactory;
    private readonly Action<string>? _log;
    private readonly bool _startThread;
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly SystemPlaybackClock _system = new();

    private AudioTimeline _timeline = AudioTimeline.Empty;
    private bool _running;
    private int _speed = 1;
    private bool _systemMode = true;
    private MediaTime _snapshot;
    private long _generation;
    private bool _disposed;
    private bool _outputFailed;
    private Thread? _thread;

    private IAudioOutput? _output;
    private AudioMixer? _mixer;
    private AudioTimeline? _mixerTimeline;
    private readonly long[] _queuedStarts = new long[BufferCount];
    private readonly float[] _mixBuffer = new float[BufferFrames * AudioFormat.Channels * 2];
    private readonly float[] _outBuffer = new float[BufferFrames * AudioFormat.Channels];
    private int _queueHead;
    private int _queueCount;
    private long _cursorSample;
    private int _threadSpeed = 1;
    private bool _needsPlay;
    private bool _hasStarted;
    private bool _outputEngaged;
    private long _appliedGeneration = -1;
    private long _underruns;

    public AudioPlaybackClock(IMediaBackend backend, Func<string?>? outputDevice = null, Action<string>? log = null)
        : this(backend, () => OpenAlAudioOutput.Open(outputDevice?.Invoke(), BufferFrames, BufferCount), log, startThread: true)
    {
    }

    public AudioPlaybackClock(IMediaBackend backend, Func<IAudioOutput> outputFactory, Action<string>? log = null, bool startThread = true)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(outputFactory);
        _backend = backend;
        _outputFactory = outputFactory;
        _log = log;
        _startThread = startThread;
    }

    /// <summary>Number of times playback ran out of queued audio and restarted from the last played sample.</summary>
    public long Underruns => Volatile.Read(ref _underruns);

    public MediaTime Position
    {
        get
        {
            lock (_gate)
            {
                return _systemMode ? _system.Position : _snapshot;
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _running;
            }
        }
    }

    public int Speed
    {
        get
        {
            lock (_gate)
            {
                return _speed;
            }
        }
    }

    public void Start(MediaTime from, int speed = 1)
    {
        speed = speed == 0 ? 1 : speed;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _running = true;
            _outputFailed = false;
            _speed = speed;
            _snapshot = from;
            if (ShouldUseAudioLocked(speed))
            {
                _system.Pause();
                _systemMode = false;
                _generation++;
                EnsureThreadLocked();
            }
            else
            {
                _generation++;
                EnterSystemLocked(from, speed, running: true);
            }

            _wake.Set();
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            if (_systemMode)
            {
                _system.Pause();
                _snapshot = _system.Position;
                _running = false;
            }
            else
            {
                if (!_running)
                {
                    return;
                }

                _running = false;
                _generation++;
            }

            _wake.Set();
        }
    }

    public void Seek(MediaTime position)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _snapshot = position;
            if (_systemMode)
            {
                _system.Seek(position);
            }
            else
            {
                _generation++;
            }

            _wake.Set();
        }
    }

    public AudioTimeline Timeline
    {
        get
        {
            lock (_gate)
            {
                return _timeline;
            }
        }
    }

    /// <summary>
    /// Replaces the audio timeline. A change of levels only (volume, mute, solo, fades) is heard from the next mixed
    /// buffer; if clips changed while playing, the engine restarts from the current position with the new mix.
    /// </summary>
    public void SetTimeline(AudioTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var levelsOnly = _timeline.HasSameLayout(timeline);
            _timeline = timeline;
            if (levelsOnly)
            {
                _wake.Set();
                return;
            }

            _generation++;
            if (_running)
            {
                var useAudio = ShouldUseAudioLocked(_speed);
                if (useAudio)
                {
                    if (_systemMode)
                    {
                        var current = _system.Position;
                        _system.Pause();
                        _systemMode = false;
                        _snapshot = current;
                    }

                    EnsureThreadLocked();
                }
                else if (!_systemMode)
                {
                    EnterSystemLocked(_snapshot, _speed, running: true);
                }
            }

            _wake.Set();
        }
    }

    public void Dispose()
    {
        Thread? thread;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _running = false;
            _generation++;
            thread = _thread;
            _wake.Set();
        }

        if (thread is not null)
        {
            if (thread != Thread.CurrentThread)
            {
                thread.Join();
            }
        }
        else
        {
            DisposeAudio();
        }

        _wake.Dispose();
    }

    internal void PumpOnce()
    {
        long generation;
        bool running;
        bool systemMode;
        bool disposed;
        bool outputFailed;
        int speed;
        AudioTimeline timeline;
        MediaTime startPosition;
        lock (_gate)
        {
            disposed = _disposed;
            running = _running;
            systemMode = _systemMode;
            outputFailed = _outputFailed;
            speed = _speed;
            generation = _generation;
            timeline = _timeline;
            startPosition = _snapshot;
        }

        if (disposed)
        {
            return;
        }

        try
        {
            if (outputFailed)
            {
                DisposeAudio();
                SwitchToSystemLocked(generation, startPosition, speed);
                return;
            }

            if (!running || systemMode)
            {
                HandleInactive(timeline, systemMode);
                return;
            }

            if ((speed != 1 && speed != 2) || !timeline.HasAudio)
            {
                StopOutput();
                if (!timeline.HasAudio)
                {
                    DisposeAudio();
                }

                SwitchToSystemLocked(generation, startPosition, speed);
                return;
            }

            PumpAudio(generation, timeline, startPosition, speed);
        }
        catch (Exception ex)
        {
            FailAudio(generation, startPosition, speed, ex);
        }
    }

    private bool ShouldUseAudioLocked(int speed) =>
        !_outputFailed && (speed == 1 || speed == 2) && _timeline.HasAudio;

    private void EnterSystemLocked(MediaTime position, int speed, bool running)
    {
        _systemMode = true;
        _system.Pause();
        _system.Seek(position);
        if (running)
        {
            _system.Start(position, speed);
        }
    }

    private void EnsureThreadLocked()
    {
        if (!_startThread || _thread is not null || _disposed)
        {
            return;
        }

        _thread = new Thread(Run) { IsBackground = true, Name = "Pixelsaurr audio", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Run()
    {
        while (true)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    break;
                }
            }

            PumpOnce();
            bool active;
            lock (_gate)
            {
                active = _running && !_systemMode && !_disposed;
            }

            _wake.WaitOne(active ? PollIntervalMilliseconds : Timeout.Infinite);
        }

        DisposeAudio();
    }

    private void PumpAudio(long generation, AudioTimeline timeline, MediaTime startPosition, int speed)
    {
        if (_output is null)
        {
            try
            {
                _output = _outputFactory();
            }
            catch (Exception ex)
            {
                FailAudio(generation, startPosition, speed, ex);
                return;
            }
        }

        if (_mixer is null || (!ReferenceEquals(_mixerTimeline, timeline) && !_mixerTimeline!.HasSameLayout(timeline)))
        {
            _mixer?.Dispose();
            _mixer = new AudioMixer(timeline, _backend.OpenAudio);
        }
        else if (!ReferenceEquals(_mixerTimeline, timeline))
        {
            _mixer.UpdateLevels(timeline);
        }

        _mixerTimeline = timeline;

        if (generation != _appliedGeneration)
        {
            StopOutput();
            _cursorSample = SampleAt(startPosition);
            _threadSpeed = speed;
            _needsPlay = true;
            _hasStarted = false;
            _appliedGeneration = generation;
        }
        else if (_threadSpeed != speed)
        {
            StopOutput();
            _threadSpeed = speed;
            _needsPlay = true;
            _hasStarted = false;
        }

        if (!_output.IsConnected)
        {
            FailAudio(generation, startPosition, speed, new InvalidOperationException("the output device was disconnected"));
            return;
        }

        var processed = _output.ProcessedBuffers;
        if (processed > 0)
        {
            var removed = _output.UnqueueProcessed();
            DequeueBuffers(removed);
        }

        var sourcePlaying = _output.IsPlaying;
        if (!sourcePlaying && !_needsPlay && _hasStarted)
        {
            var positionSample = _queueCount > 0 ? _queuedStarts[_queueHead] : _cursorSample;
            StopOutput();
            _cursorSample = positionSample;
            _needsPlay = true;
            _hasStarted = false;
            var count = Interlocked.Increment(ref _underruns);
            _log?.Invoke($"Audio underrun #{count}; restarting at sample {positionSample}");
            PublishIfCurrent(generation, SampleToTime(positionSample));
        }
        else if (sourcePlaying && _queueCount > 0)
        {
            var currentStart = _queuedStarts[_queueHead];
            var offset = Math.Clamp(_output.SampleOffset, 0, BufferFrames);
            PublishIfCurrent(generation, SampleToTime(currentStart + (long)offset * _threadSpeed));
        }

        while (_queueCount < BufferCount)
        {
            if (!IsCurrent(generation) || !FillBuffer(generation, speed))
            {
                return;
            }
        }

        if (_needsPlay && _queueCount > 0)
        {
            _output.Play();
            _needsPlay = false;
            _hasStarted = true;
            _outputEngaged = true;
        }
    }

    private bool FillBuffer(long generation, int speed)
    {
        var timelineFrames = BufferFrames * speed;
        _mixer!.MixInto(_cursorSample, timelineFrames, _mixBuffer);
        if (!IsCurrent(generation))
        {
            return false;
        }

        var output = _outBuffer.AsSpan(0, BufferFrames * AudioFormat.Channels);
        if (speed == 1)
        {
            for (var i = 0; i < output.Length; i++)
            {
                output[i] = Clip(_mixBuffer[i]);
            }
        }
        else
        {
            for (var i = 0; i < BufferFrames; i++)
            {
                var source = i * 2 * AudioFormat.Channels;
                output[i * AudioFormat.Channels] = Clip(_mixBuffer[source]);
                output[i * AudioFormat.Channels + 1] = Clip(_mixBuffer[source + 1]);
            }
        }

        _output!.Queue(output);
        EnqueueBufferStart(_cursorSample);
        _cursorSample += timelineFrames;
        _outputEngaged = true;
        return true;
    }

    private bool IsCurrent(long generation)
    {
        lock (_gate)
        {
            return !_disposed && _running && !_systemMode && _generation == generation;
        }
    }

    private void PublishIfCurrent(long generation, MediaTime position)
    {
        lock (_gate)
        {
            if (!_disposed && _running && !_systemMode && _generation == generation)
            {
                _snapshot = position;
            }
        }
    }

    private void HandleInactive(AudioTimeline timeline, bool systemMode)
    {
        if (!timeline.HasAudio)
        {
            DisposeAudio();
            return;
        }

        StopOutput();
        if (!systemMode && _mixer is not null && !ReferenceEquals(_mixerTimeline, timeline))
        {
            _mixer.Dispose();
            _mixer = null;
            _mixerTimeline = null;
        }
    }

    private void StopOutput()
    {
        if (_output is not null && (_outputEngaged || _queueCount > 0))
        {
            _output.StopAndClear();
        }

        ClearQueue();
        _needsPlay = false;
        _hasStarted = false;
        _outputEngaged = false;
    }

    private void FailAudio(long generation, MediaTime position, int speed, Exception exception)
    {
        DisposeAudio();
        string? reason = null;
        lock (_gate)
        {
            if (!_outputFailed)
            {
                _outputFailed = true;
                reason = exception.Message;
            }
        }

        SwitchToSystemLocked(generation, position, speed);
        if (reason is not null)
        {
            _log?.Invoke($"Audio output unavailable, using system clock: {reason}");
        }
    }

    private void SwitchToSystemLocked(long generation, MediaTime position, int speed)
    {
        lock (_gate)
        {
            if (_systemMode)
            {
                return;
            }

            var fallbackPosition = _generation == generation ? position : _snapshot;
            var fallbackSpeed = _generation == generation ? speed : _speed;
            _systemMode = true;
            _system.Pause();
            _system.Seek(fallbackPosition);
            if (_running)
            {
                _system.Start(fallbackPosition, fallbackSpeed);
            }
        }
    }

    private void DisposeAudio()
    {
        _mixer?.Dispose();
        _mixer = null;
        _mixerTimeline = null;
        if (_output is not null)
        {
            try
            {
                _output.Dispose();
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Closing audio output: {ex.Message}");
            }

            _output = null;
        }

        ClearQueue();
        _needsPlay = false;
        _hasStarted = false;
        _outputEngaged = false;
        _appliedGeneration = -1;
    }

    private void EnqueueBufferStart(long startSample)
    {
        if (_queueCount >= BufferCount)
        {
            throw new InvalidOperationException("The audio buffer queue is full.");
        }

        var tail = (_queueHead + _queueCount) % BufferCount;
        _queuedStarts[tail] = startSample;
        _queueCount++;
    }

    private void DequeueBuffers(int count)
    {
        var remove = Math.Min(count, _queueCount);
        _queueHead = (_queueHead + remove) % BufferCount;
        _queueCount -= remove;
    }

    private void ClearQueue()
    {
        _queueHead = 0;
        _queueCount = 0;
    }

    private static float Clip(float sample) => Math.Clamp(sample, -1f, 1f);

    private static long SampleAt(MediaTime time) => time.ToRational(1, AudioFormat.SampleRate);

    private static MediaTime SampleToTime(long sample) =>
        new((long)((Int128)sample * MediaTime.TicksPerSecond / AudioFormat.SampleRate));
}
