using FFmpeg.AutoGen;
using Lienzo.Core.Timeline;

namespace Lienzo.Media.FFmpeg;

/// <summary>
/// Decodes one video stream. Two raw frames are kept: <c>cur</c>, the frame displayed at the last requested time, and
/// <c>ahead</c>, the next one (read to know when <c>cur</c> stops being the answer). Only the frame that is returned is converted to BGRA.
/// </summary>
internal sealed unsafe class FFmpegVideoDecoder : IVideoDecoder
{
    private const AVPixelFormat OutputFormat = AVPixelFormat.AV_PIX_FMT_BGRA;
    private const int SwsBilinear = 2;

    /// <summary>A request this far past <c>cur</c> seeks instead of decoding every frame in between.</summary>
    private static readonly MediaTime ForwardLimit = new(3 * MediaTime.TicksPerSecond);

    private static readonly GetFormatCallback HardwareFormatCallback = SelectHardwareFormat;

    private delegate AVPixelFormat GetFormatCallback(AVCodecContext* context, AVPixelFormat* formats);

    private readonly FormatInput _input;
    private readonly int _streamIndex;
    private readonly AVRational _timeBase;
    private readonly long _startTimestamp;
    private readonly int _outputWidth;
    private readonly int _outputHeight;
    private readonly bool _hardware;
    private AVCodecContext* _codec;
    private AVBufferRef* _hardwareDevice;
    private AVPacket* _packet;
    private AVFrame* _scratch;
    private AVFrame* _cur;
    private AVFrame* _ahead;
    private AVFrame* _readback;
    private SwsContext* _scaler;
    private bool _hasCur;
    private bool _hasAhead;
    private bool _flushing;
    private bool _endOfStream;
    private MediaTime _curTime;
    private MediaTime _aheadTime;
    private VideoFrame? _curConverted;
    private MediaTime _lastTimestamp;

    private FFmpegVideoDecoder(FormatInput input, int streamIndex, AVCodecContext* codec, AVBufferRef* hardwareDevice, VideoDecodeOptions options)
    {
        _input = input;
        _streamIndex = streamIndex;
        _codec = codec;
        _hardwareDevice = hardwareDevice;
        _hardware = hardwareDevice is not null;
        var stream = input.Context->streams[streamIndex];
        _timeBase = stream->time_base;
        _startTimestamp = stream->start_time != ffmpeg.AV_NOPTS_VALUE ? stream->start_time : 0;
        Stream = input.VideoInfo(streamIndex);
        (_outputWidth, _outputHeight) = OutputSize(Stream.Width, Stream.Height, options);
        _packet = ffmpeg.av_packet_alloc();
        _scratch = ffmpeg.av_frame_alloc();
        _cur = ffmpeg.av_frame_alloc();
        _ahead = ffmpeg.av_frame_alloc();
        _readback = ffmpeg.av_frame_alloc();
    }

    public VideoStreamInfo Stream { get; }

    public bool IsHardwareAccelerated => _hardware;

    public static FFmpegVideoDecoder Open(string path, VideoDecodeOptions options)
    {
        if (options.PreferHardware && FFmpegLibraries.IsVaapiUsable)
        {
            try
            {
                var decoder = OpenCore(path, options, hardware: true);
                if (decoder.TryPrime())
                {
                    return decoder;
                }

                decoder.Dispose();
            }
            catch (MediaException)
            {
            }
        }

        return OpenCore(path, options, hardware: false);
    }

    public VideoFrame? ReadNextFrame(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_hasCur)
        {
            if (!DecodeInto(_cur, out _curTime, cancellationToken))
            {
                return null;
            }

            _hasCur = true;
            _curConverted = null;
        }
        else if (!AdvanceToNext(cancellationToken))
        {
            return null;
        }

        return _curConverted ??= Convert(_cur, _curTime);
    }

    public VideoFrame? FrameAt(MediaTime position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_hasCur)
        {
            if (!DecodeInto(_cur, out _curTime, cancellationToken))
            {
                return null;
            }

            _hasCur = true;
            _curConverted = null;
        }

        if ((position < _curTime && _curTime > MediaTime.Zero) || position - _curTime > ForwardLimit)
        {
            Seek(position, cancellationToken);
            if (!DecodeInto(_cur, out _curTime, cancellationToken))
            {
                return null;
            }

            _hasCur = true;
            _curConverted = null;
        }

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_hasAhead && !_endOfStream)
            {
                _hasAhead = DecodeInto(_ahead, out _aheadTime, cancellationToken);
            }

            if (!_hasAhead || _aheadTime > position)
            {
                break;
            }

            Swap();
        }

        return _curConverted ??= Convert(_cur, _curTime);
    }

    public void Dispose()
    {
        if (_scaler is not null)
        {
            ffmpeg.sws_freeContext(_scaler);
            _scaler = null;
        }

        FreeFrame(ref _scratch);
        FreeFrame(ref _cur);
        FreeFrame(ref _ahead);
        FreeFrame(ref _readback);
        var packet = _packet;
        ffmpeg.av_packet_free(&packet);
        _packet = null;
        var codec = _codec;
        ffmpeg.avcodec_free_context(&codec);
        _codec = null;
        var device = _hardwareDevice;
        ffmpeg.av_buffer_unref(&device);
        _hardwareDevice = null;
        _input.Dispose();
    }

    private static FFmpegVideoDecoder OpenCore(string path, VideoDecodeOptions options, bool hardware)
    {
        var input = FormatInput.Open(path);
        AVBufferRef* device = null;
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
            if (hardware)
            {
                device = CreateVaapiDevice(decoder);
                if (device is null)
                {
                    ffmpeg.avcodec_free_context(&codec);
                    throw new MediaException(MediaError.CodecNotFound, "no VAAPI decoding for " + path);
                }

                codec->hw_device_ctx = ffmpeg.av_buffer_ref(device);
                codec->get_format = new AVCodecContext_get_format_func { Pointer = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(HardwareFormatCallback) };
            }
            else
            {
                codec->thread_count = 0;
            }

            var result = ffmpeg.avcodec_open2(codec, decoder, null);
            if (result < 0)
            {
                ffmpeg.avcodec_free_context(&codec);
                ffmpeg.av_buffer_unref(&device);
                throw new MediaException(MediaError.CodecNotFound, $"{path}: {FFmpegLibraries.ErrorText(result)}");
            }

            return new FFmpegVideoDecoder(input, streamIndex, codec, device, options);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    private static AVBufferRef* CreateVaapiDevice(AVCodec* decoder)
    {
        var supported = false;
        for (var i = 0; ; i++)
        {
            var config = ffmpeg.avcodec_get_hw_config(decoder, i);
            if (config is null)
            {
                break;
            }

            if (config->device_type == AVHWDeviceType.AV_HWDEVICE_TYPE_VAAPI
                && (config->methods & 0x01 /* AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX */) != 0)
            {
                supported = true;
                break;
            }
        }

        if (!supported)
        {
            return null;
        }

        AVBufferRef* device = null;
        return ffmpeg.av_hwdevice_ctx_create(&device, AVHWDeviceType.AV_HWDEVICE_TYPE_VAAPI, null, null, 0) < 0 ? null : device;
    }

    private static AVPixelFormat SelectHardwareFormat(AVCodecContext* context, AVPixelFormat* formats)
    {
        for (var format = formats; *format != AVPixelFormat.AV_PIX_FMT_NONE; format++)
        {
            if (*format == AVPixelFormat.AV_PIX_FMT_VAAPI)
            {
                return *format;
            }
        }

        return AVPixelFormat.AV_PIX_FMT_NONE;
    }

    /// <summary>Decodes the first frame so a hardware decoder that opens but cannot decode this stream is rejected early.</summary>
    private bool TryPrime()
    {
        try
        {
            if (!DecodeInto(_cur, out _curTime, CancellationToken.None))
            {
                return false;
            }

            _hasCur = true;
            _ = Convert(_cur, _curTime);
            return true;
        }
        catch (MediaException)
        {
            return false;
        }
    }

    private void Swap()
    {
        var previous = _cur;
        _cur = _ahead;
        _ahead = previous;
        ffmpeg.av_frame_unref(_ahead);
        _curTime = _aheadTime;
        _hasAhead = false;
        _curConverted = null;
    }

    private bool AdvanceToNext(CancellationToken cancellationToken)
    {
        if (!_hasAhead && !_endOfStream)
        {
            _hasAhead = DecodeInto(_ahead, out _aheadTime, cancellationToken);
        }

        if (!_hasAhead)
        {
            return false;
        }

        Swap();
        return true;
    }

    private void Seek(MediaTime position, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = position.ToRational(_timeBase.num, _timeBase.den) + _startTimestamp;
        var result = ffmpeg.av_seek_frame(_input.Context, _streamIndex, target, ffmpeg.AVSEEK_FLAG_BACKWARD);
        if (result < 0)
        {
            throw new MediaException(MediaError.DecodeFailed, $"seek: {FFmpegLibraries.ErrorText(result)}");
        }

        ffmpeg.avcodec_flush_buffers(_codec);
        ffmpeg.av_frame_unref(_cur);
        ffmpeg.av_frame_unref(_ahead);
        _hasCur = false;
        _hasAhead = false;
        _flushing = false;
        _endOfStream = false;
        _curConverted = null;
    }

    private bool DecodeInto(AVFrame* destination, out MediaTime time, CancellationToken cancellationToken)
    {
        time = default;
        while (!_endOfStream)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var received = ffmpeg.avcodec_receive_frame(_codec, _scratch);
            if (received == 0)
            {
                var timestamp = _scratch->best_effort_timestamp;
                time = timestamp == ffmpeg.AV_NOPTS_VALUE
                    ? _lastTimestamp + Stream.FrameRate.FrameDuration
                    : FormatInput.ToTime(timestamp - _startTimestamp, _timeBase);
                _lastTimestamp = time;
                ffmpeg.av_frame_unref(destination);
                ffmpeg.av_frame_move_ref(destination, _scratch);
                return true;
            }

            if (received == ffmpeg.AVERROR_EOF)
            {
                _endOfStream = true;
                break;
            }

            if (received != ffmpeg.AVERROR(ffmpeg.EAGAIN))
            {
                throw new MediaException(MediaError.DecodeFailed, FFmpegLibraries.ErrorText(received));
            }

            FeedDecoder();
        }

        return false;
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

    private VideoFrame Convert(AVFrame* source, MediaTime timestamp)
    {
        if ((AVPixelFormat)source->format == AVPixelFormat.AV_PIX_FMT_VAAPI)
        {
            ffmpeg.av_frame_unref(_readback);
            var transferred = ffmpeg.av_hwframe_transfer_data(_readback, source, 0);
            if (transferred < 0)
            {
                throw new MediaException(MediaError.DecodeFailed, "hardware readback: " + FFmpegLibraries.ErrorText(transferred));
            }

            source = _readback;
        }

        _scaler = ffmpeg.sws_getCachedContext(
            _scaler,
            source->width, source->height, (AVPixelFormat)source->format,
            _outputWidth, _outputHeight, OutputFormat,
            SwsBilinear, null, null, null);
        if (_scaler is null)
        {
            throw new MediaException(MediaError.DecodeFailed, $"no scaler for pixel format {(AVPixelFormat)source->format}");
        }

        var stride = _outputWidth * 4;
        var pixels = new byte[stride * _outputHeight];
        fixed (byte* destination = pixels)
        {
            var planes = new byte*[] { destination, null, null, null };
            var strides = new[] { stride, 0, 0, 0 };
            ffmpeg.sws_scale(_scaler, source->data, source->linesize, 0, source->height, planes, strides);
        }

        return new VideoFrame(_outputWidth, _outputHeight, stride, pixels, timestamp);
    }

    private static void FreeFrame(ref AVFrame* frame)
    {
        var local = frame;
        ffmpeg.av_frame_free(&local);
        frame = null;
    }

    private static (int Width, int Height) OutputSize(int width, int height, VideoDecodeOptions options)
    {
        if (width <= 0 || height <= 0)
        {
            return (Math.Max(2, width), Math.Max(2, height));
        }

        var scale = 1.0;
        if (options.MaxWidth > 0)
        {
            scale = Math.Min(scale, options.MaxWidth / (double)width);
        }

        if (options.MaxHeight > 0)
        {
            scale = Math.Min(scale, options.MaxHeight / (double)height);
        }

        return scale >= 1 ? (Even(width), Even(height)) : (Even(width * scale), Even(height * scale));

        static int Even(double value) => Math.Max(2, (int)Math.Round(value / 2) * 2);
    }
}
