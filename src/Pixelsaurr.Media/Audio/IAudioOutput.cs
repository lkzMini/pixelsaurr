namespace Pixelsaurr.Media.Audio;

/// <summary>
/// Output device used by the audio clock: a queue of 48 kHz stereo float buffers on one source. Not thread-safe;
/// the clock owns it from its audio thread.
/// </summary>
public interface IAudioOutput : IDisposable
{
    /// <summary>False once the device has been unplugged or has stopped working.</summary>
    bool IsConnected { get; }

    /// <summary>True while the source is playing.</summary>
    bool IsPlaying { get; }

    /// <summary>Frames into the buffer currently playing.</summary>
    int SampleOffset { get; }

    /// <summary>Buffers already played and waiting to be unqueued.</summary>
    int ProcessedBuffers { get; }

    /// <summary>Queues one clipped 48 kHz stereo float block.</summary>
    void Queue(ReadOnlySpan<float> samples);

    /// <summary>Unqueues every processed buffer and returns how many were removed.</summary>
    int UnqueueProcessed();

    void Play();

    /// <summary>Stops the source and discards all queued buffers.</summary>
    void StopAndClear();
}
