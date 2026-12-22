namespace Pixelsaurr.Media.Audio;

/// <summary>
/// A microphone delivering 48 kHz mono 16-bit frames. Not thread-safe: the recorder owns it and serializes every call.
/// </summary>
public interface IAudioInput : IDisposable
{
    /// <summary>False once the device has been unplugged or has stopped working.</summary>
    bool IsConnected { get; }

    /// <summary>Frames captured and not yet read.</summary>
    int AvailableFrames { get; }

    void StartCapture();

    /// <summary>Reads up to <paramref name="destination"/>.Length frames and returns how many were read.</summary>
    int Read(Span<short> destination);

    void StopCapture();
}
