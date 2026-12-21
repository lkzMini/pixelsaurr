using Silk.NET.OpenAL;

namespace Lienzo.Media.Audio;

/// <summary>OpenAL Soft streaming output (docs/DECISIONS.md D-025). One source, fixed reusable buffers.</summary>
public sealed unsafe class OpenAlAudioOutput : IAudioOutput
{
    private const int StereoFloat32 = 0x10011;

    private readonly ALContext _alc;
    private readonly AL _al;
    private readonly Device* _device;
    private readonly Context* _context;
    private readonly uint _source;
    private readonly uint[] _bufferIds;
    private readonly uint[] _freeIds;
    private readonly uint[] _scratch;
    private readonly short[] _int16;
    private readonly bool _float32;
    private int _freeCount;
    private bool _disposed;

    private OpenAlAudioOutput(ALContext alc, AL al, Device* device, Context* context, uint source, uint[] bufferIds, int bufferFrames)
    {
        _alc = alc;
        _al = al;
        _device = device;
        _context = context;
        _source = source;
        _bufferIds = bufferIds;
        _freeIds = new uint[bufferIds.Length];
        _scratch = new uint[bufferIds.Length];
        _int16 = new short[bufferFrames * AudioFormat.Channels];
        _float32 = al.IsExtensionPresent("AL_EXT_float32");
        ResetFree();
    }

    /// <summary>Opens <paramref name="deviceName"/> (null = default) and creates a 48 kHz context and one source.</summary>
    public static OpenAlAudioOutput Open(string? deviceName, int bufferFrames, int bufferCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bufferFrames, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(bufferCount, 1);
        var soft = OperatingSystem.IsWindows();
        ALContext? alc = null;
        Device* device = null;
        Context* context = null;
        var al = (AL?)null;
        try
        {
            alc = ALContext.GetApi(soft);
            device = alc.OpenDevice(string.IsNullOrWhiteSpace(deviceName) ? null : deviceName);
            if (device == null)
            {
                throw new InvalidOperationException($"OpenAL could not open output device '{deviceName ?? "default"}'.");
            }

            var attributes = stackalloc int[] { (int)ContextAttributes.Frequency, AudioFormat.SampleRate, 0 };
            context = alc.CreateContext(device, attributes);
            if (context == null)
            {
                throw new InvalidOperationException("OpenAL could not create an audio context.");
            }

            if (!alc.MakeContextCurrent(context))
            {
                throw new InvalidOperationException("OpenAL could not activate the audio context.");
            }

            al = AL.GetApi(soft);
            uint source;
            al.GenSources(1, &source);
            al.SetSourceProperty(source, SourceFloat.Gain, 1f);
            al.SetSourceProperty(source, SourceFloat.Pitch, 1f);
            al.SetSourceProperty(source, SourceBoolean.SourceRelative, true);

            var buffers = new uint[bufferCount];
            fixed (uint* p = buffers)
            {
                al.GenBuffers(bufferCount, p);
            }

            return new OpenAlAudioOutput(alc, al, device, context, source, buffers, bufferFrames);
        }
        catch
        {
            if (context != null)
            {
                alc?.MakeContextCurrent(null);
                alc?.DestroyContext(context);
            }

            if (device != null)
            {
                alc?.CloseDevice(device);
            }

            throw;
        }
    }

    public bool IsPlaying
    {
        get
        {
            _al.GetSourceProperty(_source, GetSourceInteger.SourceState, out int state);
            return (SourceState)state == SourceState.Playing;
        }
    }

    public int SampleOffset
    {
        get
        {
            _al.GetSourceProperty(_source, GetSourceInteger.SampleOffset, out int offset);
            return offset;
        }
    }

    public int ProcessedBuffers
    {
        get
        {
            _al.GetSourceProperty(_source, GetSourceInteger.BuffersProcessed, out int processed);
            return processed;
        }
    }

    private int QueuedBuffers
    {
        get
        {
            _al.GetSourceProperty(_source, GetSourceInteger.BuffersQueued, out int queued);
            return queued;
        }
    }

    public void Queue(ReadOnlySpan<float> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (samples.Length % AudioFormat.Channels != 0)
        {
            throw new ArgumentException("The block must contain whole stereo frames.", nameof(samples));
        }

        if (_freeCount == 0)
        {
            throw new InvalidOperationException("No free OpenAL buffers.");
        }

        var bufferId = _freeIds[--_freeCount];
        if (_float32)
        {
            fixed (float* p = samples)
            {
                _al.BufferData(bufferId, (BufferFormat)StereoFloat32, p, samples.Length * sizeof(float), AudioFormat.SampleRate);
            }
        }
        else
        {
            if (_int16.Length < samples.Length)
            {
                throw new ArgumentException("The block is larger than the configured buffer.", nameof(samples));
            }

            for (var i = 0; i < samples.Length; i++)
            {
                var value = Math.Clamp(samples[i], -1f, 1f);
                _int16[i] = (short)Math.Clamp((int)MathF.Round(value * 32767f), short.MinValue, short.MaxValue);
            }

            fixed (short* p = _int16)
            {
                _al.BufferData(bufferId, BufferFormat.Stereo16, p, samples.Length * sizeof(short), AudioFormat.SampleRate);
            }
        }

        _al.SourceQueueBuffers(_source, 1, &bufferId);
    }

    public int UnqueueProcessed()
    {
        var processed = ProcessedBuffers;
        if (processed <= 0)
        {
            return 0;
        }

        var count = Math.Min(processed, _bufferIds.Length);
        fixed (uint* p = _scratch)
        {
            _al.SourceUnqueueBuffers(_source, count, p);
        }

        for (var i = 0; i < count; i++)
        {
            _freeIds[_freeCount++] = _scratch[i];
        }

        return count;
    }

    public void Play()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _al.SourcePlay(_source);
    }

    public void StopAndClear()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _al.SourceStop(_source);
        var queued = Math.Min(QueuedBuffers, _bufferIds.Length);
        if (queued > 0)
        {
            fixed (uint* p = _scratch)
            {
                _al.SourceUnqueueBuffers(_source, queued, p);
            }
        }

        ResetFree();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StopAndClear();
        _disposed = true;
        var source = _source;
        _al.DeleteSources(1, &source);
        fixed (uint* p = _bufferIds)
        {
            _al.DeleteBuffers(_bufferIds.Length, p);
        }

        _alc.MakeContextCurrent(null);
        _alc.DestroyContext(_context);
        _alc.CloseDevice(_device);
    }

    private void ResetFree()
    {
        Array.Copy(_bufferIds, _freeIds, _bufferIds.Length);
        _freeCount = _bufferIds.Length;
    }
}
