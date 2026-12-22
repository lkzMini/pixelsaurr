using Lienzo.Core.Timeline;
using Lienzo.Media.Audio;

namespace Lienzo.App.ViewModels;

/// <summary>Why a stretch of sound will be distorted.</summary>
public enum Distortion
{
    None,

    /// <summary>It was recorded that way: nothing done here repairs it.</summary>
    InTheRecording,

    /// <summary>Volume or effects push it past the most that can be played.</summary>
    TooLoud,
}

/// <summary>The loudest the sound goes, each way, over a stretch of time.</summary>
public readonly record struct SoundPeak(float Low, float High, Distortion Distortion);

/// <summary>
/// What a clip on an audio row is going to sound like, for drawing it: the file's peaks, or the improved ones, at the
/// clip and row volume and through its fades.
/// </summary>
public sealed class ClipSound(
    Waveform original, Waveform? improved, AudioClip levels, double rowVolume, bool isSilenced, bool hearsOriginal)
{
    private const float RecordedFull = 0.999f;
    private const float PlaybackFull = 0.99f;

    /// <summary>Muted, or left out because another row is being listened to alone.</summary>
    public bool IsSilenced => isSilenced || rowVolume <= 0 || levels.Volume <= 0;

    /// <summary>The original is being heard, and the improved sound is there to compare it with.</summary>
    public bool Compares => hearsOriginal && improved is not null;

    /// <summary>What will be heard between two moments of the timeline.</summary>
    public SoundPeak Heard(MediaTime from, MediaTime to) => Peak(hearsOriginal ? original : improved ?? original, from, to, Gain(from));

    /// <summary>The improved sound, while the original is the one being heard.</summary>
    public SoundPeak Improved(MediaTime from, MediaTime to) => Peak(improved ?? original, from, to, Gain(from));

    /// <summary>The file as it is, without volume, fades or effects.</summary>
    public SoundPeak Untouched(MediaTime from, MediaTime to) => Peak(original, from, to, 1);

    private double Gain(MediaTime time) => IsSilenced
        ? 0
        : rowVolume * levels.Volume * AudioMixer.FadeGain(
            (time - levels.Start).TotalSeconds, levels.Duration.TotalSeconds, levels.FadeIn.TotalSeconds, levels.FadeOut.TotalSeconds);

    private SoundPeak Peak(Waveform waveform, MediaTime from, MediaTime to, double gain)
    {
        var source = levels.SourceIn + (from - levels.Start);
        var first = waveform.BucketAt(source);
        var last = Math.Max(first, waveform.BucketAt(source + (to - from)));
        var (low, high, recorded) = (0f, 0f, 0f);
        for (var i = first; i <= last; i++)
        {
            low = Math.Min(low, waveform.Min[i]);
            high = Math.Max(high, waveform.Max[i]);
            recorded = Math.Max(recorded, Math.Max(-original.Min[i], original.Max[i]));
        }

        low = (float)(low * gain);
        high = (float)(high * gain);
        var loudest = Math.Max(-low, high);
        var distortion = gain <= 0 ? Distortion.None
            : loudest > 1 ? Distortion.TooLoud
            : recorded >= RecordedFull ? Distortion.InTheRecording
            : loudest >= PlaybackFull ? Distortion.TooLoud
            : Distortion.None;
        return new SoundPeak(Math.Max(-1, low), Math.Min(1, high), distortion);
    }
}
