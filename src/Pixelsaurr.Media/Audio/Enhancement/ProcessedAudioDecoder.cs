using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Audio.Enhancement;

/// <summary>
/// A decoder that passes its sound through the effects while <see cref="Processing"/> is set, and hands it over
/// untouched while it is not. Positions stay the same: after a jump it starts a little earlier and throws that away, so
/// the effects have settled when the wanted sample arrives.
/// </summary>
public sealed class ProcessedAudioDecoder(IAudioDecoder inner) : IAudioDecoder
{
    private const int PrerollFrames = AudioFormat.SampleRate / 2;
    private const int BlockFrames = 1024;

    private readonly List<float> _ready = [];
    private VoiceChain? _chain;
    private long _next;
    private long _fed;
    private long _discard;
    private bool _ended;

    public AudioProcessing? Processing { get; set; }

    public AudioStreamInfo Stream => inner.Stream;

    public int SampleRate => inner.SampleRate;

    public int Channels => inner.Channels;

    public AudioBlock? ReadNext(CancellationToken cancellationToken = default) =>
        Processing is null ? inner.ReadNext(cancellationToken) : ReadAt(Time(_next), cancellationToken);

    public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default)
    {
        if (Processing is not { } processing)
        {
            _chain = null;
            return inner.ReadAt(position, cancellationToken);
        }

        var start = Math.Max(0, position.ToRational(1, AudioFormat.SampleRate));
        if (_chain is null || start != _next)
        {
            _chain = new VoiceChain();
            _ready.Clear();
            _fed = Math.Max(0, start - PrerollFrames);
            _discard = start - _fed;
            _next = start;
            _ended = false;
        }

        _chain.Update(processing);
        while (!_ended && _ready.Count < (_discard + BlockFrames) * AudioFormat.Channels)
        {
            var block = inner.ReadAt(Time(_fed), cancellationToken);
            if (block is null || block.FrameCount == 0)
            {
                Flush(_chain);
                break;
            }

            _chain.Process(block.Samples.AsSpan(0, block.FrameCount * AudioFormat.Channels), _ready);
            _fed += block.FrameCount;
            Skip();
        }

        Skip();
        var frames = (int)Math.Min(BlockFrames, Math.Min(_ready.Count / AudioFormat.Channels, _fed - _next));
        if (frames <= 0 || _discard > 0)
        {
            return null;
        }

        var samples = new float[frames * AudioFormat.Channels];
        _ready.CopyTo(0, samples, 0, samples.Length);
        _ready.RemoveRange(0, samples.Length);
        var result = new AudioBlock(Time(_next), AudioFormat.SampleRate, AudioFormat.Channels, samples);
        _next += frames;
        return result;
    }

    public void Dispose() => inner.Dispose();

    private static MediaTime Time(long sample) => MediaTime.FromRational(sample, 1, AudioFormat.SampleRate);

    /// <summary>Pushes silence after the end of the file until everything that went in has come out.</summary>
    private void Flush(VoiceChain chain)
    {
        _ended = true;
        chain.Process(new float[Spectrum.Size * 2 * AudioFormat.Channels], _ready);
    }

    private void Skip()
    {
        var frames = (int)Math.Min(_discard, _ready.Count / AudioFormat.Channels);
        _ready.RemoveRange(0, frames * AudioFormat.Channels);
        _discard -= frames;
    }
}
