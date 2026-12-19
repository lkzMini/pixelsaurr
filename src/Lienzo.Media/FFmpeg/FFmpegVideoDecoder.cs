using FFmpeg.AutoGen;

namespace Lienzo.Media.FFmpeg;

internal sealed unsafe class FFmpegVideoDecoder : IVideoDecoder
{
    private const AVPixelFormat OutputFormat = AVPixelFormat.AV_PIX_FMT_BGRA;

    private readonly FormatInput _input;
    private readonly int _streamIndex;
    private readonly AVRational _timeBase;
    private readonly int _outputWidth;
    private readonly int _outputHeight;
    private AVCodecContext* _codec;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private SwsContext* _scaler;
    private bool _flushing;
    private bool _finished;
    private TimeSpan _skipUntil = TimeSpan.MinValue;

    private FFmpegVideoDecoder(FormatInput input, int streamIndex, AVCodecContext* codec, VideoDecodeOptions options)
    {
        _input = input;
        _streamIndex = streamIndex;
        _codec = codec;
        _timeBase = input.Context->streams[streamIndex]->time_base;
        Stream = input.VideoInfo(streamIndex);
        (_outputWidth, _outputHeight) = OutputSize(Stream.Width, Stream.Height, options);
        _packet = ffmpeg.av_packet_alloc();
        _frame = ffmpeg.av_frame_alloc();
    }

    public VideoStreamInfo Stream { get; }

    public static FFmpegVideoDecoder Open(string path, VideoDecodeOptions options)
    {
        var input = FormatInput.Open(path);
        try
        {
            AVCodec* decoder = null;
            var streamIndex = ffmpeg.av_find_best_stream(input.Context, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0);
            if (streamIndex == ffmpeg.AVERROR_DECODER_NOT_FOUND)
            {
                throw new MediaException(MediaError.CodecNotFound, path);
            }

            if (streamIndex < 0)
            {
                throw new MediaException(MediaError.NoVideoStream, path);
            }

            var codec = ffmpeg.avcodec_alloc_context3(decoder);
            ffmpeg.avcodec_parameters_to_context(codec, input.Context->streams[streamIndex]->codecpar);
            codec->thread_count = 0;
            var result = ffmpeg.avcodec_open2(codec, decoder, null);
            if (result < 0)
            {
                ffmpeg.avcodec_free_context(&codec);
                throw new MediaException(MediaError.CodecNotFound, $"{path}: {FFmpegLibraries.ErrorText(result)}");
            }

            return new FFmpegVideoDecoder(input, streamIndex, codec, options);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public VideoFrame? ReadNextFrame(CancellationToken cancellationToken = default)
    {
        while (!_finished)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var received = ffmpeg.avcodec_receive_frame(_codec, _frame);
            if (received == 0)
            {
                var timestamp = FormatInput.ToTime(_frame->best_effort_timestamp, _timeBase);
                if (timestamp < _skipUntil)
                {
                    ffmpeg.av_frame_unref(_frame);
                    continue;
                }

                _skipUntil = TimeSpan.MinValue;
                var output = Convert(timestamp);
                ffmpeg.av_frame_unref(_frame);
                return output;
            }

            if (received == ffmpeg.AVERROR_EOF)
            {
                _finished = true;
                break;
            }

            if (received != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                throw new MediaException(MediaError.DecodeFailed, FFmpegLibraries.ErrorText(received));
            }

            FeedDecoder();
        }

        return null;
    }

    public void Seek(TimeSpan position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = (long)(position.TotalSeconds / ffmpeg.av_q2d(_timeBase));
        var result = ffmpeg.av_seek_frame(_input.Context, _streamIndex, target, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0)
        {
            throw new MediaException(MediaError.DecodeFailed, $"seek: {FFmpegLibraries.ErrorText(result)}");
        }

        ffmpeg.avcodec_flush_buffers(_codec);
        _flushing = false;
        _finished = false;
        _skipUntil = position - HalfFrame();
    }

    public void Dispose()
    {
        if (_scaler is not null)
        {
            ffmpeg.sws_freeContext(_scaler);
            _scaler = null;
        }

        var frame = _frame;
        ffmpeg.av_frame_free(&frame);
        _frame = null;
        var packet = _packet;
        ffmpeg.av_packet_free(&packet);
        _packet = null;
        var codec = _codec;
        ffmpeg.avcodec_free_context(&codec);
        _codec = null;
        _input.Dispose();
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
                    var sent = ffmpeg.avcodec_send_packet(_codec, _packet);
                    if (sent < 0 && sent != ffmpeg.AVERROR(ffmpeg.EAGAIN))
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

    private VideoFrame Convert(TimeSpan timestamp)
    {
        _scaler = ffmpeg.sws_getCachedContext(
            _scaler,
            _frame->width, _frame->height, (AVPixelFormat)_frame->format,
            _outputWidth, _outputHeight, OutputFormat,
            ffmpeg.SWS_BILINEAR, null, null, null);
        if (_scaler is null)
        {
            throw new MediaException(MediaError.DecodeFailed, $"no scaler for pixel format {(AVPixelFormat)_frame->format}");
        }

        var stride = _outputWidth * 4;
        var pixels = new byte[stride * _outputHeight];
        fixed (byte* destination = pixels)
        {
            var planes = new byte*[] { destination, null, null, null };
            var strides = new[] { stride, 0, 0, 0 };
            ffmpeg.sws_scale(_scaler, _frame->data, _frame->linesize, 0, _frame->height, planes, strides);
        }

        return new VideoFrame(_outputWidth, _outputHeight, stride, pixels, timestamp);
    }

    private TimeSpan HalfFrame() =>
        Stream.FramesPerSecond > 0 ? TimeSpan.FromSeconds(0.5 / Stream.FramesPerSecond) : TimeSpan.Zero;

    private static (int Width, int Height) OutputSize(int width, int height, VideoDecodeOptions options)
    {
        return (options.TargetWidth, options.TargetHeight) switch
        {
            (> 0, > 0) => (options.TargetWidth, options.TargetHeight),
            (> 0, _) => (options.TargetWidth, Even(height * options.TargetWidth / (double)width)),
            (_, > 0) => (Even(width * options.TargetHeight / (double)height), options.TargetHeight),
            _ => (width, height),
        };

        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);
    }
}
