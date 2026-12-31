using Pixelsaurr.Core.Timeline;

using Pixelsaurr.Media.Audio.Enhancement;

namespace Pixelsaurr.Media.Audio;

/// <summary>
/// Mixes an <see cref="AudioTimeline"/> into 48 kHz stereo float blocks, one thread at a time. It applies per-track
/// mute/solo and volume, and per-clip volume and linear fade-in/fade-out; the output is not clipped (headroom is kept
/// until the device conversion). Clips whose file cannot be opened or decoded contribute silence. The mixer owns the
/// decoders it opens through the factory and closes the least recently used ones when more than the limit are active.
/// </summary>
public sealed class AudioMixer : IDisposable
{
    private const int AheadFrames = AudioFormat.SampleRate;

    private AudioTimeline _timeline;
    private readonly Func<string, IAudioDecoder> _openDecoder;
    private readonly int _maxOpenDecoders;
    private readonly Dictionary<Guid, DecoderSlot> _decoders = [];
    private readonly HashSet<string> _unreadable = [];
    private long _clock;

    public AudioMixer(AudioTimeline timeline, Func<string, IAudioDecoder> openDecoder, int maxOpenDecoders = 16)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(openDecoder);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxOpenDecoders, 1);
        _timeline = timeline;
        _openDecoder = openDecoder;
        _maxOpenDecoders = maxOpenDecoders;
    }

    /// <summary>Files that could not be opened or read to the end of their clip, which were heard as silence.</summary>
    public IReadOnlyCollection<string> UnreadableFiles => _unreadable;

    /// <summary>Takes the levels of a timeline with the same layout, keeping the open decoders.</summary>
    public void UpdateLevels(AudioTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        if (!_timeline.HasSameLayout(timeline))
        {
            throw new ArgumentException("The timeline has different clips.", nameof(timeline));
        }

        _timeline = timeline;
    }

    /// <summary>
    /// Mixes <paramref name="frameCount"/> samples starting at timeline sample <paramref name="startSample"/>
    /// (<see cref="AudioFormat.SampleRate"/> samples per second). Clips occupy the samples nearest their timeline times.
    /// </summary>
    public AudioBlock Mix(long startSample, int frameCount, CancellationToken cancellationToken = default)
    {
        var samples = new float[frameCount * AudioFormat.Channels];
        MixInto(startSample, frameCount, samples, cancellationToken);
        var timestamp = MediaTime.FromRational(startSample, 1, AudioFormat.SampleRate);
        return new AudioBlock(timestamp, AudioFormat.SampleRate, AudioFormat.Channels, samples);
    }

    /// <summary>Mixes into <paramref name="destination"/> (at least <c>frameCount × channels</c> floats), overwriting it.</summary>
    public void MixInto(long startSample, int frameCount, float[] destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentOutOfRangeException.ThrowIfNegative(frameCount);
        if (destination.Length < frameCount * AudioFormat.Channels)
        {
            throw new ArgumentException("Destination is too small for the requested frames.", nameof(destination));
        }

        cancellationToken.ThrowIfCancellationRequested();
        Array.Clear(destination, 0, frameCount * AudioFormat.Channels);
        var rangeEnd = startSample + frameCount;
        foreach (var track in _timeline.Tracks)
        {
            if (!track.IsAudible || track.Volume <= 0)
            {
                continue;
            }

            var lowered = track.LowerDuring.Count > 0 ? Lowering(track, startSample, frameCount) : null;
            foreach (var clip in track.Clips)
            {
                var clipStart = SampleAt(clip.Start);
                var clipEnd = SampleAt(clip.Start + clip.Duration);
                if (clipEnd <= startSample || clipStart >= rangeEnd)
                {
                    continue;
                }

                MixClip(track.Volume, clip, clipStart, clipEnd, Math.Max(startSample, clipStart), Math.Min(rangeEnd, clipEnd), startSample, lowered, destination, cancellationToken);
            }
        }

        OpenAhead(rangeEnd, cancellationToken);
    }

    /// <summary>
    /// Opens one of the clips about to start, and finds its first sound. Several clips starting together would
    /// otherwise open all their files between two buffers, which on a slow disk is heard as a cut.
    /// </summary>
    private void OpenAhead(long from, CancellationToken cancellationToken)
    {
        if (_decoders.Count >= _maxOpenDecoders && _decoders.Values.All(d => _clock - d.LastUsed < _maxOpenDecoders))
        {
            return;
        }

        foreach (var track in _timeline.Tracks.Where(t => t.IsAudible && t.Volume > 0))
        {
            foreach (var clip in track.Clips)
            {
                var start = SampleAt(clip.Start);
                if (start < from || start >= from + AheadFrames || clip.Volume <= 0 || _decoders.ContainsKey(clip.Id))
                {
                    continue;
                }

                if (DecoderFor(clip) is { } decoder)
                {
                    try
                    {
                        decoder.Processing = null;
                        decoder.Source.ReadAt(clip.SourceIn.Scaled(1 / clip.Speed), cancellationToken);
                    }
                    catch (MediaException)
                    {
                        // Silent when its time comes, like any other file that cannot be read.
                    }
                }

                return;
            }
        }
    }

    /// <summary>
    /// How much of a clip's sound comes through at <paramref name="offset"/> from its start, given its linear fades. All
    /// four in the same unit.
    /// </summary>
    public static double FadeGain(double offset, double length, double fadeIn, double fadeOut)
    {
        var gain = 1.0;
        if (fadeIn > 0 && offset < fadeIn)
        {
            gain *= Math.Max(0, offset / fadeIn);
        }

        if (fadeOut > 0 && length - offset < fadeOut)
        {
            gain *= Math.Max(0, (length - offset) / fadeOut);
        }

        return gain;
    }

    /// <summary>Seconds the music takes to go down before the voice, and to come back after it.</summary>
    public const double LowerSeconds = 0.25;
    public const double RaiseSeconds = 0.6;

    /// <summary>The gain of a lowered row at every sample of a block: a function of the time alone, so seeking changes nothing.</summary>
    private static float[] Lowering(AudioTrack track, long startSample, int frameCount)
    {
        var gains = new float[frameCount];
        Array.Fill(gains, 1f);
        var low = track.LoweredGain;
        var down = (long)(LowerSeconds * AudioFormat.SampleRate);
        var up = (long)(RaiseSeconds * AudioFormat.SampleRate);
        foreach (var range in track.LowerDuring)
        {
            var from = SampleAt(range.Start);
            var to = SampleAt(range.End);
            var first = Math.Max(startSample, from - down);
            var last = Math.Min(startSample + frameCount, to + up);
            for (var sample = first; sample < last; sample++)
            {
                var amount = sample < from ? (sample - (from - down)) / (double)down
                    : sample > to ? 1 - (sample - to) / (double)up
                    : 1;
                var gain = (float)(1 - (1 - low) * amount);
                gains[sample - startSample] = Math.Min(gains[sample - startSample], gain);
            }
        }

        return gains;
    }

    public void Dispose()
    {
        foreach (var slot in _decoders.Values)
        {
            slot.Decoder?.Source.Dispose();
        }

        _decoders.Clear();
    }

    private static long SampleAt(MediaTime time) => time.ToRational(1, AudioFormat.SampleRate);

    private void MixClip(
        double trackVolume,
        AudioClip clip,
        long clipStart,
        long clipEnd,
        long from,
        long to,
        long rangeStart,
        float[]? lowered,
        float[] output,
        CancellationToken cancellationToken)
    {
        var gain = trackVolume * Math.Max(0, clip.Volume);
        if (gain <= 0)
        {
            return;
        }

        var decoder = DecoderFor(clip);
        if (decoder is null)
        {
            return;
        }

        decoder.Processing = clip.Processing;

        var clipFrames = clipEnd - clipStart;
        var fadeIn = Math.Clamp(SampleAt(clip.FadeIn), 0, clipFrames);
        var fadeOut = Math.Clamp(SampleAt(clip.FadeOut), 0, clipFrames);
        var sourceSample = SampleAt(clip.SourceIn.Scaled(1 / clip.Speed)) + (from - clipStart);
        var remaining = (int)(to - from);
        var outputFrame = (int)(from - rangeStart);
        var clipOffset = from - clipStart;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AudioBlock? block;
            try
            {
                var sourceTime = MediaTime.FromRational(sourceSample, 1, AudioFormat.SampleRate);
                block = decoder.Source.ReadAt(sourceTime, cancellationToken);
            }
            catch (MediaException)
            {
                _unreadable.Add(clip.Path);
                DropDecoder(clip.Id);
                return;
            }

            if (block is null || block.FrameCount == 0)
            {
                return;
            }

            var take = Math.Min(remaining, block.FrameCount);
            var samples = block.Samples;
            for (var i = 0; i < take; i++)
            {
                var envelope = gain * FadeGain(clipOffset + i, clipFrames, fadeIn, fadeOut);
                var target = (outputFrame + i) * AudioFormat.Channels;
                var source = i * AudioFormat.Channels;
                var factor = (float)envelope;
                if (lowered is not null)
                {
                    factor *= lowered[outputFrame + i];
                }

                output[target] += samples[source] * factor;
                output[target + 1] += samples[source + 1] * factor;
            }

            sourceSample += take;
            remaining -= take;
            outputFrame += take;
            clipOffset += take;
        }
    }

    private OpenClip? DecoderFor(AudioClip clip)
    {
        if (_decoders.TryGetValue(clip.Id, out var existing))
        {
            existing.LastUsed = ++_clock;
            return existing.Decoder;
        }

        OpenClip? decoder;
        try
        {
            decoder = OpenClip.From(_openDecoder(clip.Path), clip.Speed);
        }
        catch (Exception ex) when (ex is MediaException or IOException or UnauthorizedAccessException)
        {
            _unreadable.Add(clip.Path);
            decoder = null;
        }

        _decoders[clip.Id] = new DecoderSlot(decoder, ++_clock);
        TrimDecoders();
        return decoder;
    }

    private void DropDecoder(Guid clipId)
    {
        if (_decoders.Remove(clipId, out var slot))
        {
            slot.Decoder?.Source.Dispose();
        }
    }

    private void TrimDecoders()
    {
        while (_decoders.Count > _maxOpenDecoders)
        {
            var oldest = _decoders.MinBy(pair => pair.Value.LastUsed);
            oldest.Value.Decoder?.Source.Dispose();
            _decoders.Remove(oldest.Key);
        }
    }

    /// <summary>The sound of a clip's file: with the track's effects, and then faster or slower.</summary>
    private sealed record OpenClip(ProcessedAudioDecoder Effects, IAudioDecoder Source)
    {
        public AudioProcessing? Processing
        {
            set => Effects.Processing = value;
        }

        public static OpenClip From(IAudioDecoder file, double speed)
        {
            var effects = new ProcessedAudioDecoder(file);
            return new OpenClip(effects, speed == 1 ? effects : new StretchedAudioDecoder(effects, speed));
        }
    }

    private sealed class DecoderSlot(OpenClip? decoder, long lastUsed)
    {
        public OpenClip? Decoder { get; } = decoder;

        public long LastUsed { get; set; } = lastUsed;
    }
}
