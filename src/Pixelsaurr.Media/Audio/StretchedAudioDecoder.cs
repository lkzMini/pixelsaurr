using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Audio;

/// <summary>
/// A file heard faster or slower with its pitch unchanged (overlap and add of short pieces, each one moved a little to
/// where it continues best the one before). Positions are those of the stretched sound: at speed 2, second 1 is second 2
/// of the file. The pieces line up again every second, so a sample comes out the same wherever the reading started, and
/// playback and export hear the same thing.
/// </summary>
public sealed class StretchedAudioDecoder(IAudioDecoder inner, double speed) : IAudioDecoder
{
    private const int Hop = 960;
    private const int Search = 480;
    private const int Realign = 50;
    private const int Channel = AudioFormat.Channels;

    private readonly List<float> _source = [];
    private long _sourceStart;
    private long? _sourceEnd;
    private (long Frame, int Previous, int Shift) _last = (-1, 0, 0);
    private long _next;

    public AudioStreamInfo Stream => inner.Stream;

    public int SampleRate => inner.SampleRate;

    public int Channels => inner.Channels;

    public AudioBlock? ReadNext(CancellationToken cancellationToken = default) =>
        ReadAt(MediaTime.FromRational(_next, 1, AudioFormat.SampleRate), cancellationToken);

    public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default)
    {
        var start = Math.Max(0, position.ToRational(1, AudioFormat.SampleRate));
        var frame = start / Hop;
        var nominal = Nominal(frame);
        if (_sourceEnd is { } end && nominal >= end)
        {
            return null;
        }

        var (previous, shift) = Shifts(frame, cancellationToken);
        var offset = (int)(start % Hop);
        var samples = new float[(Hop - offset) * Channel];
        var current = Read(nominal + shift, Hop, cancellationToken);
        if (frame == 0)
        {
            Array.Copy(current, offset * Channel, samples, 0, samples.Length);
        }
        else
        {
            var tail = Read(Nominal(frame - 1) + previous + Hop, Hop, cancellationToken);
            for (var i = offset; i < Hop; i++)
            {
                var into = (float)(0.5 - 0.5 * Math.Cos(Math.PI * i / Hop));
                for (var c = 0; c < Channel; c++)
                {
                    samples[(i - offset) * Channel + c] = current[i * Channel + c] * into + tail[i * Channel + c] * (1 - into);
                }
            }
        }

        _next = start + Hop - offset;
        return new AudioBlock(MediaTime.FromRational(start, 1, AudioFormat.SampleRate), AudioFormat.SampleRate, Channel, samples);
    }

    public void Dispose() => inner.Dispose();

    private long Nominal(long frame) => (long)Math.Round(frame * Hop * speed);

    /// <summary>How far the piece before <paramref name="frame"/> and the piece itself are moved from their places.</summary>
    private (int Previous, int Shift) Shifts(long frame, CancellationToken token)
    {
        if (_last.Frame == frame)
        {
            return (_last.Previous, _last.Shift);
        }

        var from = frame - frame % Realign;
        var shift = 0;
        var previous = 0;
        if (_last.Frame >= from && _last.Frame < frame)
        {
            (from, shift) = (_last.Frame, _last.Shift);
        }
        else if (from > 0 && from == frame)
        {
            // The first piece of a group fades in from the last one of the group before.
            previous = Shifts(frame - 1, token).Shift;
        }

        for (var k = from + 1; k <= frame; k++)
        {
            token.ThrowIfCancellationRequested();
            previous = shift;
            shift = k % Realign == 0 ? 0 : BestShift(Nominal(k - 1) + previous + Hop, Nominal(k), token);
        }

        _last = (frame, previous, shift);
        return (previous, shift);
    }

    /// <summary>The move, around <paramref name="place"/>, that looks most like what follows the piece before.</summary>
    private int BestShift(long wanted, long place, CancellationToken token)
    {
        var target = Read(wanted, Hop, token);
        var around = Read(place - Search, Hop + 2 * Search, token);
        var best = 0;
        var bestScore = double.NegativeInfinity;
        for (var shift = -Search; shift <= Search; shift += 2)
        {
            double match = 0, energy = 1e-9;
            var at = (shift + Search) * Channel;
            for (var i = 0; i < Hop * Channel; i += 4 * Channel)
            {
                var sample = around[at + i] + around[at + i + 1];
                match += sample * (target[i] + target[i + 1]);
                energy += sample * sample;
            }

            var score = match / Math.Sqrt(energy);
            if (score > bestScore + 1e-9 || score >= bestScore - 1e-9 && Math.Abs(shift) < Math.Abs(best))
            {
                best = shift;
                bestScore = Math.Max(score, bestScore);
            }
        }

        return best;
    }

    /// <summary>Samples of the file, silence outside it. What is well behind is forgotten.</summary>
    private float[] Read(long first, int frames, CancellationToken token)
    {
        var result = new float[frames * Channel];
        var from = Math.Max(0, first);
        var to = first + frames;
        if (to <= from)
        {
            return result;
        }

        var held = _sourceStart + _source.Count / Channel;
        if (from < _sourceStart || from > held)
        {
            _source.Clear();
            _sourceStart = held = from;
        }

        while (held < to && (_sourceEnd is not { } end || held < end))
        {
            var block = inner.ReadAt(MediaTime.FromRational(held, 1, AudioFormat.SampleRate), token);
            if (block is null || block.FrameCount == 0)
            {
                _sourceEnd = held;
                break;
            }

            _source.AddRange(block.Samples.AsSpan(0, block.FrameCount * Channel));
            held += block.FrameCount;
        }

        for (var i = from; i < Math.Min(to, held); i++)
        {
            var source = (int)(i - _sourceStart) * Channel;
            var target = (int)(i - first) * Channel;
            result[target] = _source[source];
            result[target + 1] = _source[source + 1];
        }

        // Keep enough behind for the next pieces, which may look back a little.
        var forget = (int)Math.Min(_source.Count / Channel, Math.Max(0, from - _sourceStart - 2 * AudioFormat.SampleRate));
        if (forget > AudioFormat.SampleRate)
        {
            _source.RemoveRange(0, forget * Channel);
            _sourceStart += forget;
        }

        return result;
    }
}
