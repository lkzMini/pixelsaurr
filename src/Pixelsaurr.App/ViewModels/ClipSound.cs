using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.App.ViewModels;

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
        var source = levels.SourceAt(from);
        var first = waveform.BucketAt(source);
        var last = Math.Max(first, waveform.BucketAt(source + (to - from).Scaled(levels.Speed)));
        var (low, high) = waveform.Range(first, last);
        var recorded = Loudest(original, first, last);
        low = (float)(low * gain);
        high = (float)(high * gain);
        return new SoundPeak(Math.Max(-1, low), Math.Min(1, high), DistortionOf(Math.Max(-low, high), recorded, gain));
    }

    private static float Loudest(Waveform waveform, int first, int last)
    {
        var (low, high) = waveform.Range(first, last);
        return Math.Max(-low, high);
    }

    private static Distortion DistortionOf(float loudest, float recorded, double gain) =>
        gain <= 0 ? Distortion.None
        : loudest > 1 ? Distortion.TooLoud
        : recorded >= RecordedFull ? Distortion.InTheRecording
        : loudest >= PlaybackFull ? Distortion.TooLoud
        : Distortion.None;

    /// <summary>
    /// The worst distortion anywhere in the clip. Whole blocks that stay clear of it even without their fades are passed
    /// over, so hours of sound take no time.
    /// </summary>
    public Distortion Worst()
    {
        if (IsSilenced)
        {
            return Distortion.None;
        }

        var heard = hearsOriginal ? original : improved ?? original;
        var first = heard.BucketAt(levels.SourceIn);
        var last = heard.BucketAt(levels.SourceAt(levels.Start + levels.Duration));
        var most = rowVolume * levels.Volume;
        var worst = Distortion.None;
        for (var block = first; block <= last && worst != Distortion.TooLoud; block += Waveform.BlockBuckets)
        {
            var end = Math.Min(last, block + Waveform.BlockBuckets - 1);
            if (DistortionOf((float)(Loudest(heard, block, end) * most), Loudest(original, block, end), most) <= worst)
            {
                continue;
            }

            for (var i = block; i <= end; i++)
            {
                var time = levels.Start + (new MediaTime((long)((Int128)i * heard.Duration.Ticks / heard.BucketCount)) - levels.SourceIn).Scaled(1 / levels.Speed);
                var gain = Gain(MediaTime.Max(time, levels.Start));
                var found = DistortionOf((float)(Loudest(heard, i, i) * gain), Loudest(original, i, i), gain);
                worst = found > worst ? found : worst;
            }
        }

        return worst;
    }
}
