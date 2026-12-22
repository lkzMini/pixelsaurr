using System.Buffers.Binary;
using FFmpeg.AutoGen;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.FFmpeg;

/// <summary>
/// Decodes one audio stream to interleaved 48 kHz stereo float PCM. A short buffer holds the samples decoded ahead of the
/// caller. Seeking rewinds to the previous packet, decodes forward and drops the samples before the requested one, so a
/// block always starts at the sample the caller asked for and consecutive blocks cover the stream without gaps or overlaps.
/// </summary>
internal sealed unsafe class FFmpegAudioDecoder : IAudioDecoder
{
    private const int OutputSampleRate = AudioFormat.SampleRate;
    private const int OutputChannels = AudioFormat.Channels;

    private const AVSampleFormat OutputFormat = AVSampleFormat.AV_SAMPLE_FMT_FLT;
    private const int BlockFrames = 2048;

    /// <summary>A request this far past the buffered samples seeks instead of decoding every sample in between.</summary>
    private const int ForwardLimitFrames = 2 * OutputSampleRate;

    /// <summary>
    /// How much audio is decoded and discarded before a seek target. Codecs with inter-frame state (AAC overlap,
    /// MP3 bit reservoir, Vorbis/Opus overlap) need earlier packets decoded to produce the exact samples at the target.
    /// </summary>
    private const int SeekPreRollFrames = OutputSampleRate;

    /// <summary>Upper bound for silence inserted at a timestamp gap, so a malformed file cannot exhaust memory.</summary>
    private const int MaxGapFrames = 10 * OutputSampleRate;

    /// <summary>A hole in the timestamps this long is silence that was never stored, not the rounding of a clock.</summary>
    private const int SmallestGapFrames = OutputSampleRate / 10;

    /// <summary>Damaged packets in a row that are skipped before giving the file up.</summary>
    internal const int MaxBadPackets = 500;

    private readonly FormatInput _input;
    private readonly int _streamIndex;
    private readonly AVRational _timeBase;
    private readonly long _startTimestamp;
    private readonly MediaTime? _end;
    private AVCodecContext* _codec;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private SwrContext* _resampler;
    private float[] _samples = new float[OutputSampleRate];
    private int _offsetFrames;
    private int _bufferedFrames;
    private long _bufferStart;
    private long _readPosition;
    private MediaTime _lastTimestamp;
    private bool _needAnchor = true;
    private bool _flushing;
    private bool _endOfStream;
    private bool _drained;
    private int _badPackets;
    private (int SampleRate, int Format, int Channels, ulong Layout) _resamplerInput;
    private AudioBlock? _lastBlock;
    private long _lastBlockStart;
    private readonly Dictionary<long, int> _skipSamplesByPts = [];

    private FFmpegAudioDecoder(FormatInput input, int streamIndex, AVCodecContext* codec)
    {
        _input = input;
        _streamIndex = streamIndex;
        _codec = codec;
        var stream = input.Context->streams[streamIndex];
        _timeBase = stream->time_base;
        _startTimestamp = input.AudioOrigin(streamIndex);
        Stream = input.AudioInfo(streamIndex);
        if (Stream.Duration > MediaTime.Zero)
        {
            _end = Stream.Duration + FormatInput.ToTime((stream->start_time != ffmpeg.AV_NOPTS_VALUE ? stream->start_time : 0) - _startTimestamp, _timeBase);
        }

        _packet = ffmpeg.av_packet_alloc();
        _frame = ffmpeg.av_frame_alloc();
    }

    public AudioStreamInfo Stream { get; }

    public int SampleRate => OutputSampleRate;

    public int Channels => OutputChannels;

    public static FFmpegAudioDecoder Open(string path)
    {
        var input = FormatInput.Open(path);
        try
        {
            AVCodec* decoder = null;
            var streamIndex = ffmpeg.av_find_best_stream(input.Context, AVMediaType.AVMEDIA_TYPE_AUDIO, -1, -1, &decoder, 0);
            if (streamIndex == ffmpeg.AVERROR_DECODER_NOT_FOUND)
            {
                throw new MediaException(MediaError.CodecNotFound, path);
            }

            if (streamIndex < 0)
            {
                throw new MediaException(MediaError.NoAudioStream, path);
            }

            var codec = ffmpeg.avcodec_alloc_context3(decoder);
            ffmpeg.avcodec_parameters_to_context(codec, input.Context->streams[streamIndex]->codecpar);
            var result = ffmpeg.avcodec_open2(codec, decoder, null);
            if (result < 0)
            {
                ffmpeg.avcodec_free_context(&codec);
                throw new MediaException(MediaError.CodecNotFound, $"{path}: {FFmpegLibraries.ErrorText(result)}");
            }

            return new FFmpegAudioDecoder(input, streamIndex, codec);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public AudioBlock? ReadNext(CancellationToken cancellationToken = default) => ReadBlock(cancellationToken);

    public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (position >= _end)
        {
            return null;
        }

        var target = Math.Max(0, SampleIndex(position));
        if (TryReadCached(target, out var cached))
        {
            _readPosition = target;
            return cached;
        }

        var cold = _bufferedFrames == 0 && target - _bufferStart > OutputSampleRate;
        if (target < _bufferStart || target > BufferEnd + ForwardLimitFrames || cold)
        {
            Seek(target);
        }

        _readPosition = target;
        return ReadBlock(cancellationToken);
    }

    public void Dispose()
    {
        FreeResampler();
        FreeFrame(ref _frame);
        var packet = _packet;
        ffmpeg.av_packet_free(&packet);
        _packet = null;
        var codec = _codec;
        ffmpeg.avcodec_free_context(&codec);
        _codec = null;
        _input.Dispose();
    }

    private long BufferEnd => _bufferStart + _bufferedFrames;

    /// <summary>
    /// Serves a request that starts inside the last returned block from its remaining samples, so sequential reads in
    /// smaller blocks do not discard the rest of the decoded block or seek backwards to it.
    /// </summary>
    private bool TryReadCached(long target, out AudioBlock? block)
    {
        block = null;
        if (_lastBlock is null || target < _lastBlockStart || target >= _lastBlockStart + _lastBlock.FrameCount)
        {
            return false;
        }

        var offset = (int)(target - _lastBlockStart);
        if (offset == 0)
        {
            block = _lastBlock;
            return true;
        }

        var frames = _lastBlock.FrameCount - offset;
        var samples = new float[frames * OutputChannels];
        Array.Copy(_lastBlock.Samples, offset * OutputChannels, samples, 0, samples.Length);
        block = new AudioBlock(
            MediaTime.FromRational(target, 1, OutputSampleRate),
            _lastBlock.SampleRate,
            _lastBlock.Channels,
            samples);
        return true;
    }

    /// <summary>The sample whose interval contains <paramref name="time"/> (floor), negative before the start.</summary>
    private static long SampleIndex(MediaTime time)
    {
        var scaled = (Int128)time.Ticks * OutputSampleRate;
        var quotient = scaled / MediaTime.TicksPerSecond;
        return (long)(scaled % MediaTime.TicksPerSecond < 0 ? quotient - 1 : quotient);
    }

    private AudioBlock? ReadBlock(CancellationToken cancellationToken)
    {
        if (_readPosition < _bufferStart)
        {
            _readPosition = _bufferStart;
        }

        EnsureBuffered(_readPosition + BlockFrames, cancellationToken);
        if (BufferEnd <= _readPosition)
        {
            return null;
        }

        var drop = _readPosition - _bufferStart;
        if (drop > 0)
        {
            Consume((int)drop);
        }

        var frames = Math.Min(BlockFrames, _bufferedFrames);
        if (frames <= 0)
        {
            return null;
        }

        var blockStart = _bufferStart;
        var timestamp = MediaTime.FromRational(blockStart, 1, OutputSampleRate);
        var samples = new float[frames * OutputChannels];
        Array.Copy(_samples, _offsetFrames * OutputChannels, samples, 0, samples.Length);
        Consume(frames);
        var block = new AudioBlock(timestamp, OutputSampleRate, OutputChannels, samples);
        _lastBlock = block;
        _lastBlockStart = blockStart;
        return block;
    }

    private bool EnsureBuffered(long endExclusive, CancellationToken cancellationToken)
    {
        while (BufferEnd < endExclusive)
        {
            if (!DecodeNext(cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private bool DecodeNext(CancellationToken cancellationToken)
    {
        while (!_endOfStream)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var received = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (received == 0)
            {
                _badPackets = 0;
                AppendFrame(_frame);
                ffmpeg.av_frame_unref(_frame);
                return true;
            }

            if (received == ffmpeg.AVERROR_EOF)
            {
                _endOfStream = true;
                break;
            }

            if (received != ffmpeg.AVERROR(ffmpeg.EAGAIN) && !IsSkippable(received))
            {
                throw new MediaException(MediaError.DecodeFailed, FFmpegLibraries.ErrorText(received));
            }

            FeedDecoder();
        }

        if (!_drained && _resampler is not null)
        {
            _drained = true;
            var capacity = Math.Max(256, ffmpeg.swr_get_out_samples(_resampler, 0));
            var samples = new float[capacity * OutputChannels];
            var converted = Convert(null, samples, capacity);
            if (converted > 0)
            {
                Append(samples, converted);
                return true;
            }
        }

        return false;
    }

    private void AppendFrame(AVFrame* frame)
    {
        if (frame->nb_samples <= 0)
        {
            return;
        }

        EnsureResampler(frame);
        var capacity = ffmpeg.swr_get_out_samples(_resampler, frame->nb_samples);
        if (capacity < 0)
        {
            throw new MediaException(MediaError.DecodeFailed, "resampler: " + FFmpegLibraries.ErrorText(capacity));
        }

        capacity = Math.Max(capacity, frame->nb_samples + 256);
        var samples = new float[capacity * OutputChannels];
        var converted = Convert(frame, samples, capacity);
        var timestamp = FrameTime(frame);
        var frameTimestamp = frame->best_effort_timestamp != ffmpeg.AV_NOPTS_VALUE
            ? frame->best_effort_timestamp
            : frame->pts;
        if (frameTimestamp != ffmpeg.AV_NOPTS_VALUE
            && _skipSamplesByPts.Remove(frameTimestamp, out var skipSamples)
            && frame->sample_rate > 0)
        {
            timestamp += MediaTime.FromRational(skipSamples, 1, frame->sample_rate);
        }

        _lastTimestamp = timestamp;
        AppendAnchored(samples, converted, SampleIndex(timestamp));
    }

    private void AppendAnchored(float[] samples, int frames, long start)
    {
        if (frames <= 0)
        {
            return;
        }

        if (_needAnchor)
        {
            if (start > _bufferStart)
            {
                AppendSilence((int)Math.Min(start - _bufferStart, MaxGapFrames));
            }
            else if (start < _bufferStart)
            {
                var drop = _bufferStart - start;
                if (drop >= frames)
                {
                    return;
                }

                Array.Copy(samples, (int)drop * OutputChannels, samples, 0, (frames - (int)drop) * OutputChannels);
                frames -= (int)drop;
            }

            _needAnchor = false;
        }
        else if (start - BufferEnd >= SmallestGapFrames && start - BufferEnd <= MaxGapFrames)
        {
            AppendSilence((int)(start - BufferEnd));
        }

        Append(samples, frames);
    }

    private void Append(float[] source, int frames)
    {
        if (frames <= 0)
        {
            return;
        }

        EnsureCapacity(frames);
        var start = (_offsetFrames + _bufferedFrames) * OutputChannels;
        Array.Copy(source, 0, _samples, start, frames * OutputChannels);
        _bufferedFrames += frames;
    }

    private void AppendSilence(int frames)
    {
        if (frames <= 0)
        {
            return;
        }

        EnsureCapacity(frames);
        var start = (_offsetFrames + _bufferedFrames) * OutputChannels;
        Array.Clear(_samples, start, frames * OutputChannels);
        _bufferedFrames += frames;
    }

    private void EnsureCapacity(int frames)
    {
        var needed = (_offsetFrames + _bufferedFrames + frames) * OutputChannels;
        if (needed <= _samples.Length)
        {
            return;
        }

        var live = _bufferedFrames * OutputChannels;
        if (_offsetFrames > 0)
        {
            Array.Copy(_samples, _offsetFrames * OutputChannels, _samples, 0, live);
            _offsetFrames = 0;
            needed = (_bufferedFrames + frames) * OutputChannels;
            if (needed <= _samples.Length)
            {
                return;
            }
        }

        var capacity = _samples.Length;
        while (capacity < needed)
        {
            capacity *= 2;
        }

        var grown = new float[capacity];
        Array.Copy(_samples, 0, grown, 0, live);
        _samples = grown;
    }

    private void Consume(int frames)
    {
        _offsetFrames += frames;
        _bufferedFrames -= frames;
        _bufferStart += frames;
        if (_bufferedFrames == 0)
        {
            _offsetFrames = 0;
        }
    }

    private void EnsureResampler(AVFrame* frame)
    {
        var input = (frame->sample_rate, frame->format, frame->ch_layout.nb_channels, frame->ch_layout.u.mask);
        if (_resampler is not null)
        {
            if (input == _resamplerInput)
            {
                return;
            }

            // The sound changes format halfway, as in files joined end to end: finish what the old one holds.
            var rest = new float[Math.Max(256, ffmpeg.swr_get_out_samples(_resampler, 0)) * OutputChannels];
            var frames = Convert(null, rest, rest.Length / OutputChannels);
            if (!_needAnchor)
            {
                Append(rest, frames);
            }

            FreeResampler();
        }

        _resamplerInput = input;

        var outputLayout = default(AVChannelLayout);
        ffmpeg.av_channel_layout_default(&outputLayout, OutputChannels);
        var inputLayout = frame->ch_layout;
        SwrContext* resampler = null;
        var result = ffmpeg.swr_alloc_set_opts2(
            &resampler,
            &outputLayout,
            OutputFormat,
            OutputSampleRate,
            &inputLayout,
            (AVSampleFormat)frame->format,
            frame->sample_rate,
            0,
            null);
        if (result < 0 || resampler is null)
        {
            throw new MediaException(MediaError.DecodeFailed, "resampler: " + FFmpegLibraries.ErrorText(result));
        }

        _resampler = resampler;
        result = ffmpeg.swr_init(_resampler);
        if (result < 0)
        {
            FreeResampler();
            throw new MediaException(MediaError.DecodeFailed, "resampler: " + FFmpegLibraries.ErrorText(result));
        }
    }

    private void FreeResampler()
    {
        if (_resampler is null)
        {
            return;
        }

        var resampler = _resampler;
        ffmpeg.swr_free(&resampler);
        _resampler = null;
    }

    private int Convert(AVFrame* frame, float[] destination, int capacityFrames)
    {
        fixed (float* output = destination)
        {
            var planes = stackalloc byte*[1];
            planes[0] = (byte*)output;
            var result = ffmpeg.swr_convert(
                _resampler,
                planes,
                capacityFrames,
                frame is null ? null : frame->extended_data,
                frame is null ? 0 : frame->nb_samples);
            if (result < 0)
            {
                throw new MediaException(MediaError.DecodeFailed, "resample: " + FFmpegLibraries.ErrorText(result));
            }

            return result;
        }
    }

    private MediaTime FrameTime(AVFrame* frame)
    {
        var timestamp = frame->best_effort_timestamp;
        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            timestamp = frame->pts;
        }

        if (timestamp == ffmpeg.AV_NOPTS_VALUE)
        {
            return _lastTimestamp + MediaTime.FromRational(frame->nb_samples, 1, frame->sample_rate);
        }

        return FormatInput.ToTime(timestamp - _startTimestamp, _timeBase);
    }

    private void Seek(long target)
    {
        var preRollTarget = Math.Max(0, target - SeekPreRollFrames);
        var preRollPosition = MediaTime.FromRational(preRollTarget, 1, OutputSampleRate);
        var timestamp = preRollPosition.ToRational(_timeBase.num, _timeBase.den) + _startTimestamp;
        if (preRollTarget == 0)
        {
            timestamp--;
        }

        var result = ffmpeg.av_seek_frame(_input.Context, _streamIndex, timestamp, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0)
        {
            throw new MediaException(MediaError.DecodeFailed, "seek: " + FFmpegLibraries.ErrorText(result));
        }

        ffmpeg.avcodec_flush_buffers(_codec);
        ffmpeg.av_frame_unref(_frame);
        if (_resampler is not null)
        {
            ffmpeg.swr_close(_resampler);
            result = ffmpeg.swr_init(_resampler);
            if (result < 0)
            {
                throw new MediaException(MediaError.DecodeFailed, "resampler: " + FFmpegLibraries.ErrorText(result));
            }
        }

        _offsetFrames = 0;
        _bufferedFrames = 0;
        _bufferStart = target;
        _readPosition = target;
        _lastTimestamp = preRollPosition;
        _needAnchor = true;
        _flushing = false;
        _endOfStream = false;
        _drained = false;
        _lastBlock = null;
        _skipSamplesByPts.Clear();
    }

    private void FeedDecoder()
    {
        if (_flushing)
        {
            ffmpeg.avcodec_send_packet(_codec, null);
            return;
        }

        while (true)
        {
            var read = ffmpeg.av_read_frame(_input.Context, _packet);
            if (read < 0)
            {
                _flushing = true;
                ffmpeg.avcodec_send_packet(_codec, null);
                return;
            }

            try
            {
                if (_packet->stream_index == _streamIndex)
                {
                    RecordSkipSamples(_packet);
                    var sent = ffmpeg.avcodec_send_packet(_codec, _packet);
                    if (sent < 0 && sent != ffmpeg.AVERROR(ffmpeg.EAGAIN) && !IsSkippable(sent))
                    {
                        throw new MediaException(MediaError.DecodeFailed, FFmpegLibraries.ErrorText(sent));
                    }

                    return;
                }
            }
            finally
            {
                ffmpeg.av_packet_unref(_packet);
            }
        }
    }

    /// <summary>One damaged packet costs its few milliseconds, not the rest of the file.</summary>
    private bool IsSkippable(int error) => error == ffmpeg.AVERROR_INVALIDDATA && ++_badPackets <= MaxBadPackets;

    private void RecordSkipSamples(AVPacket* packet)
    {
        if (packet->pts == ffmpeg.AV_NOPTS_VALUE)
        {
            return;
        }

        for (var i = 0; i < packet->side_data_elems; i++)
        {
            var sideData = packet->side_data[i];
            if (sideData.type != AVPacketSideDataType.AV_PKT_DATA_SKIP_SAMPLES || sideData.size < sizeof(int))
            {
                continue;
            }

            var skipSamples = BinaryPrimitives.ReadInt32LittleEndian(new ReadOnlySpan<byte>(sideData.data, sizeof(int)));
            if (skipSamples > 0)
            {
                _skipSamplesByPts[packet->pts] = skipSamples;
            }

            return;
        }
    }

    private static void FreeFrame(ref AVFrame* frame)
    {
        var local = frame;
        ffmpeg.av_frame_free(&local);
        frame = null;
    }
}
