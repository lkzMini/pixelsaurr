using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Recording;

public enum RecordingError
{
    None,
    DeviceUnavailable,
    DeviceLost,
    DiskFull,
    WriteFailed,
}

public sealed class RecordingException(RecordingError error, string message, Exception? inner = null) : Exception(message, inner)
{
    public RecordingError Error { get; } = error;
}

/// <summary>
/// A finished recording. <see cref="Path"/> is null when nothing was captured. <see cref="Duration"/> is a whole number
/// of project frames and never longer than the file.
/// </summary>
public sealed record RecordingResult(string? Path, MediaTime Start, MediaTime Duration, RecordingError Error);

/// <summary>
/// Records a microphone into a new WAV file, aligned with the playback clock (docs/DECISIONS.md D-030). Opening starts
/// the capture, so levels can be metered during a countdown; <see cref="Begin"/> starts writing. Audio goes to a
/// ".part" file that is a valid WAV after every block, renamed on <see cref="Stop"/> to a name that did not exist.
/// </summary>
public sealed class VoiceRecorder : IDisposable
{
    public const int SampleRate = AudioFormat.SampleRate;
    public const string PartSuffix = ".part";

    private const int ChunkFrames = 4096;
    private const int PreRollFrames = 2 * SampleRate;
    private const int AnchorTimeoutFrames = 2 * SampleRate;
    private const int PollIntervalMilliseconds = 10;
    private const int MaxFileNumber = 9999;
    private const int FullScale = 32700;

    /// <summary>Waveform buckets per second of what is being written, for drawing it while it grows.</summary>
    public const int PeaksPerSecond = 50;

    private const int PeakFrames = SampleRate / PeaksPerSecond;

    private readonly IAudioInput _input;
    private readonly Func<string, Stream> _createFile;
    private readonly Action<string>? _log;
    private readonly Lock _gate = new();
    private readonly Thread? _thread;
    private readonly short[] _chunk = new short[ChunkFrames];
    private readonly short[] _preRoll = new short[PreRollFrames];

    private volatile bool _stopRequested;
    private State _state = State.Listening;
    private RecordingError _error;
    private long _captured;
    private long _beginCaptured;
    private long _skip;
    private long _compensation;
    private int _peak;
    private int _inputClipped;
    private int _gainPercent = 100;
    private readonly List<(float Min, float Max)> _peaks = [];
    private int _bucketFrames;
    private int _bucketMin;
    private int _bucketMax;
    private IPlaybackClock? _clock;
    private MediaTime _from;
    private WavWriter? _writer;
    private string? _finalPath;
    private bool _disposed;

    private enum State
    {
        Listening,
        WaitingForClock,
        Writing,
        Failed,
        Stopped,
    }

    internal VoiceRecorder(IAudioInput input, Func<string, Stream>? createFile = null, Action<string>? log = null, bool startThread = true)
    {
        _input = input;
        _createFile = createFile ?? (path => new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, bufferSize: 0));
        _log = log;
        _input.StartCapture();
        if (startThread)
        {
            _thread = new Thread(Run) { IsBackground = true, Name = "Pixelsaurr record", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
        }
    }

    /// <summary>Opens the microphone and starts listening.</summary>
    /// <exception cref="RecordingException">There is no usable capture device.</exception>
    public static VoiceRecorder Open(Func<IAudioInput> input, Action<string>? log = null, bool startThread = true)
    {
        ArgumentNullException.ThrowIfNull(input);
        IAudioInput? device = null;
        try
        {
            device = input();
            return new VoiceRecorder(device, log: log, startThread: startThread);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            device?.Dispose();
            throw new RecordingException(RecordingError.DeviceUnavailable, ex.Message, ex);
        }
    }

    /// <summary>
    /// Raised once, on the recording thread, when the device or the disk fails. What was captured is kept: call
    /// <see cref="Stop"/> to get it.
    /// </summary>
    public event EventHandler<RecordingError>? Failed;

    public RecordingError Error
    {
        get
        {
            lock (_gate)
            {
                return _error;
            }
        }
    }

    public MediaTime Recorded
    {
        get
        {
            lock (_gate)
            {
                return MediaTime.FromRational(_writer?.Frames ?? 0, 1, SampleRate);
            }
        }
    }

    /// <summary>Loudest sample (0–1) captured since the last call, after the gain, for a level meter.</summary>
    public float TakePeak() => Math.Min(1f, Interlocked.Exchange(ref _peak, 0) / 32767f);

    /// <summary>Whether the microphone itself delivered samples at full scale since the last call: no gain can repair that.</summary>
    public bool TakeInputClipped() => Interlocked.Exchange(ref _inputClipped, 0) != 0;

    /// <summary>Volume applied to what the microphone delivers, from now on; 1 leaves it as it comes.</summary>
    public double Gain
    {
        get => Volatile.Read(ref _gainPercent) / 100.0;
        set => Volatile.Write(ref _gainPercent, (int)Math.Round(Math.Clamp(value, 0, 4) * 100));
    }

    /// <summary>Appends to <paramref name="peaks"/> the waveform buckets written since it was last filled.</summary>
    public void CopyPeaks(List<(float Min, float Max)> peaks)
    {
        ArgumentNullException.ThrowIfNull(peaks);
        lock (_gate)
        {
            for (var i = peaks.Count; i < _peaks.Count; i++)
            {
                peaks.Add(_peaks[i]);
            }
        }
    }

    /// <summary>
    /// Creates "<paramref name="stem"/> 001.wav" (or the next free number) in <paramref name="folder"/> and records
    /// from timeline position <paramref name="from"/>. With a running <paramref name="clock"/> the audio is aligned with
    /// what the clock plays; without one it starts now. A positive <paramref name="latencyCompensation"/> moves the
    /// recorded audio earlier.
    /// </summary>
    /// <exception cref="RecordingException">The file cannot be created.</exception>
    public void Begin(string folder, string stem, MediaTime from, IPlaybackClock? clock, TimeSpan latencyCompensation)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_state == State.Failed)
            {
                throw new RecordingException(_error, "the microphone stopped working");
            }

            if (_state != State.Listening)
            {
                throw new InvalidOperationException("The recorder has already been used.");
            }

            (_writer, _finalPath) = CreateFile(folder, stem);
            _from = from;
            _clock = clock;
            _compensation = (long)(latencyCompensation.TotalSeconds * SampleRate);
            _beginCaptured = _captured;
            _state = State.WaitingForClock;
            if (clock is null)
            {
                Anchor(_captured + _compensation);
            }
        }
    }

    /// <summary>Stops the capture and closes the file, padded with silence to a whole frame of <paramref name="rate"/>.</summary>
    public RecordingResult Stop(FrameRate rate)
    {
        StopThread();
        Pump();
        lock (_gate)
        {
            var result = new RecordingResult(null, _from, MediaTime.Zero, _error);
            if (_state == State.Stopped)
            {
                return result;
            }

            var failed = _state == State.Failed;
            _state = State.Stopped;
            StopInput();
            if (_writer is not { } writer)
            {
                return result;
            }

            _writer = null;
            var length = MediaTime.FromRational(writer.Frames, 1, SampleRate);
            var frames = rate.TimeToFrame(length);
            if (!failed && writer.Frames > 0 && rate.FrameToTime(frames) < length)
            {
                _writer = writer;
                var padded = TryPad(rate.FrameToTime(frames + 1).ToRational(1, SampleRate));
                _writer = null;
                if (padded)
                {
                    frames++;
                }
                else
                {
                    result = result with { Error = RecordingError.DiskFull };
                }
            }

            var path = writer.Path;
            writer.Dispose();
            if (frames <= 0)
            {
                Delete(path);
                return result;
            }

            return result with { Path = Publish(path), Duration = rate.FrameToTime(frames) };
        }
    }

    /// <summary>Releases the microphone. A recording still in progress is kept, never deleted.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop(FrameRate.Fps30);
        lock (_gate)
        {
            _disposed = true;
        }

        _input.Dispose();
    }

    internal void Pump()
    {
        var failure = RecordingError.None;
        lock (_gate)
        {
            if (_state is State.Failed or State.Stopped)
            {
                return;
            }

            try
            {
                var connected = _input.IsConnected;
                int read;
                while ((read = _input.Read(_chunk)) > 0)
                {
                    ApplyGain(_chunk.AsSpan(0, read));
                    Process(_chunk.AsSpan(0, read));
                }

                TryAnchor();
                if (!connected)
                {
                    failure = Fail(RecordingError.DeviceLost, "the capture device was disconnected");
                }
            }
            catch (RecordingException ex)
            {
                failure = Fail(ex.Error, ex.Message);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failure = Fail(RecordingError.DeviceLost, ex.Message);
            }
        }

        if (failure != RecordingError.None)
        {
            Failed?.Invoke(this, failure);
        }
    }

    private void Run()
    {
        while (!_stopRequested)
        {
            Pump();
            Thread.Sleep(PollIntervalMilliseconds);
        }
    }

    private void StopThread()
    {
        _stopRequested = true;
        if (_thread is not null && _thread != Thread.CurrentThread)
        {
            _thread.Join();
        }
    }

    private RecordingError Fail(RecordingError error, string reason)
    {
        _state = State.Failed;
        _error = error;
        _log?.Invoke($"Recording stopped ({error}): {reason}");
        return error;
    }

    private void ApplyGain(Span<short> samples)
    {
        var percent = Volatile.Read(ref _gainPercent);
        for (var i = 0; i < samples.Length; i++)
        {
            if (Math.Abs((int)samples[i]) >= FullScale)
            {
                Interlocked.Exchange(ref _inputClipped, 1);
            }

            if (percent != 100)
            {
                samples[i] = (short)Math.Clamp(samples[i] * percent / 100, short.MinValue, short.MaxValue);
            }
        }
    }

    private void Store(ReadOnlySpan<short> samples)
    {
        _writer!.Write(samples);
        foreach (var sample in samples)
        {
            _bucketMin = Math.Min(_bucketMin, sample);
            _bucketMax = Math.Max(_bucketMax, sample);
            if (++_bucketFrames == PeakFrames)
            {
                _peaks.Add((_bucketMin / 32768f, _bucketMax / 32768f));
                (_bucketFrames, _bucketMin, _bucketMax) = (0, 0, 0);
            }
        }
    }

    private void Process(ReadOnlySpan<short> samples)
    {
        var peak = 0;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs((int)sample));
        }

        if (peak > Volatile.Read(ref _peak))
        {
            Interlocked.Exchange(ref _peak, peak);
        }

        foreach (var sample in samples)
        {
            _preRoll[_captured++ % PreRollFrames] = sample;
        }

        if (_state != State.Writing)
        {
            return;
        }

        var skipped = (int)Math.Min(_skip, samples.Length);
        _skip -= skipped;
        Store(samples[skipped..]);
    }

    private void TryAnchor()
    {
        if (_state != State.WaitingForClock || _clock is not { } clock)
        {
            return;
        }

        var position = clock.Position;
        if (clock.IsRunning && position > _from)
        {
            Anchor(_captured - (position - _from).ToRational(1, SampleRate) + _compensation);
        }
        else if (_captured - _beginCaptured >= AnchorTimeoutFrames)
        {
            _log?.Invoke("Playback did not start; the recording is aligned with the moment it was requested");
            Anchor(_beginCaptured + _compensation);
        }
    }

    /// <summary>Starts writing at captured frame <paramref name="first"/>, which may be in the past or in the future.</summary>
    private void Anchor(long first)
    {
        _state = State.Writing;
        var oldest = Math.Max(0, _captured - PreRollFrames);
        if (first >= _captured)
        {
            _skip = first - _captured;
            return;
        }

        if (first < oldest)
        {
            WriteSilence(oldest - first);
            first = oldest;
        }

        while (first < _captured)
        {
            var index = (int)(first % PreRollFrames);
            var count = (int)Math.Min(_captured - first, PreRollFrames - index);
            Store(_preRoll.AsSpan(index, count));
            first += count;
        }
    }

    private void WriteSilence(long frames)
    {
        var silence = new short[ChunkFrames];
        while (frames > 0)
        {
            var count = (int)Math.Min(frames, silence.Length);
            Store(silence.AsSpan(0, count));
            frames -= count;
        }
    }

    private bool TryPad(long totalFrames)
    {
        try
        {
            WriteSilence(totalFrames - _writer!.Frames);
            return true;
        }
        catch (RecordingException ex)
        {
            _log?.Invoke($"Padding the recording: {ex.Message}");
            return false;
        }
    }

    private (WavWriter Writer, string FinalPath) CreateFile(string folder, string stem)
    {
        for (var number = 1; number <= MaxFileNumber; number++)
        {
            var final = System.IO.Path.Combine(folder, $"{stem} {number:000}.wav");
            var part = final + PartSuffix;
            if (File.Exists(final) || File.Exists(part))
            {
                continue;
            }

            try
            {
                return (new WavWriter(part, _createFile(part)), final);
            }
            catch (IOException) when (File.Exists(part))
            {
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new RecordingException(WavWriter.ErrorFor(ex), ex.Message, ex);
            }
        }

        throw new RecordingException(RecordingError.WriteFailed, $"no free file name for '{stem}' in {folder}");
    }

    /// <summary>Renames the finished part file; if that fails it stays where it is, still a playable WAV.</summary>
    private string Publish(string part)
    {
        var final = _finalPath!;
        var stem = final[..^".wav".Length];
        for (var attempt = 1; attempt <= MaxFileNumber; attempt++)
        {
            try
            {
                File.Move(part, final, overwrite: false);
                return final;
            }
            catch (IOException) when (File.Exists(final))
            {
                final = $"{stem} ({attempt}).wav";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log?.Invoke($"Renaming the recording: {ex.Message}");
                break;
            }
        }

        return part;
    }

    private void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log?.Invoke($"Deleting an empty recording: {ex.Message}");
        }
    }

    private void StopInput()
    {
        try
        {
            _input.StopCapture();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log?.Invoke($"Stopping the capture: {ex.Message}");
        }
    }
}
