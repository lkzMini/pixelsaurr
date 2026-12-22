namespace Pixelsaurr.Media.Audio;

/// <summary>PCM format of the audio pipeline: interleaved 32-bit float samples at 48 kHz stereo (docs/DECISIONS.md D-022).</summary>
public static class AudioFormat
{
    public const int SampleRate = 48000;

    public const int Channels = 2;
}
