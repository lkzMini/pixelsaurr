using FFmpeg.AutoGen;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.FFmpeg;

public sealed class FFmpegMediaBackend : IMediaBackend
{
    public MediaInfo Probe(string path)
    {
        using var input = FormatInput.Open(path);
        return input.ReadInfo();
    }

    public IVideoDecoder OpenVideo(string path, VideoDecodeOptions options) =>
        FFmpegVideoDecoder.Open(path, options);

    public IAudioDecoder OpenAudio(string path) => FFmpegAudioDecoder.Open(path);
}

/// <summary>Owns an AVFormatContext opened for reading, with stream info already parsed.</summary>
internal sealed unsafe class FormatInput : IDisposable
{
    private AVFormatContext* _context;

    private FormatInput(AVFormatContext* context, string path)
    {
        _context = context;
        Path = path;
    }

    public string Path { get; }

    public AVFormatContext* Context => _context;

    public static FormatInput Open(string path)
    {
        FFmpegLibraries.EnsureLoaded();

        if (!File.Exists(path))
        {
            throw new MediaException(MediaError.FileNotFound, path);
        }

        AVFormatContext* context = null;
        var result = ffmpeg.avformat_open_input(&context, path, null, null);
        if (result < 0)
        {
            throw new MediaException(MediaError.UnsupportedFormat, $"{path}: {FFmpegLibraries.ErrorText(result)}");
        }

        result = ffmpeg.avformat_find_stream_info(context, null);
        if (result < 0)
        {
            ffmpeg.avformat_close_input(&context);
            throw new MediaException(MediaError.UnsupportedFormat, $"{path}: {FFmpegLibraries.ErrorText(result)}");
        }

        return new FormatInput(context, path);
    }

    public MediaInfo ReadInfo()
    {
        var videos = new List<VideoStreamInfo>();
        var audios = new List<AudioStreamInfo>();

        for (var i = 0; i < (int)_context->nb_streams; i++)
        {
            var stream = _context->streams[i];
            var parameters = stream->codecpar;
            if (parameters->codec_type == AVMediaType.AVMEDIA_TYPE_VIDEO
                && (stream->disposition & ffmpeg.AV_DISPOSITION_ATTACHED_PIC) == 0)
            {
                videos.Add(VideoInfo(i));
            }
            else if (parameters->codec_type == AVMediaType.AVMEDIA_TYPE_AUDIO)
            {
                audios.Add(AudioInfo(i));
            }
        }

        var containerName = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)_context->iformat->name) ?? string.Empty;
        var duration = _context->duration > 0
            ? MediaTime.FromRational(_context->duration, 1, 1_000_000)
            : videos.Select(v => v.Duration).Concat(audios.Select(a => a.Duration)).DefaultIfEmpty().Max();

        return new MediaInfo(Path, containerName, duration, videos, audios);
    }

    public VideoStreamInfo VideoInfo(int index)
    {
        var stream = _context->streams[index];
        var parameters = stream->codecpar;
        var average = stream->avg_frame_rate;
        var guessed = ffmpeg.av_guess_frame_rate(_context, stream, null);
        var rate = average.num > 0 && average.den > 0 ? average : guessed;
        var frameRate = rate.num > 0 && rate.den > 0 ? new FrameRate(rate.num, rate.den) : FrameRate.Fps30;
        var variable = stream->r_frame_rate.den > 0 && average.den > 0
            && Math.Abs(ffmpeg.av_q2d(stream->r_frame_rate) - ffmpeg.av_q2d(average)) > 0.01 * ffmpeg.av_q2d(average);
        var (width, height) = DisplaySize(stream);
        return new VideoStreamInfo(
            index,
            ffmpeg.avcodec_get_name(parameters->codec_id),
            width,
            height,
            frameRate,
            StreamDuration(stream),
            variable);
    }

    /// <summary>Quarter turns clockwise needed to show the picture upright; phones record sideways and say so.</summary>
    public static int QuarterTurns(AVStream* stream)
    {
        var parameters = stream->codecpar;
        var data = ffmpeg.av_packet_side_data_get(
            parameters->coded_side_data, parameters->nb_coded_side_data, AVPacketSideDataType.AV_PKT_DATA_DISPLAYMATRIX);
        if (data is null || data->size < (ulong)sizeof(int_array9))
        {
            return 0;
        }

        // The angle is counterclockwise, and not a number when the matrix is broken.
        var angle = ffmpeg.av_display_rotation_get(in *(int_array9*)data->data);
        return double.IsFinite(angle) ? (((int)Math.Round(-angle / 90) % 4) + 4) % 4 : 0;
    }

    /// <summary>The size the picture is shown at: with square pixels and upright.</summary>
    private (int Width, int Height) DisplaySize(AVStream* stream)
    {
        var (width, height) = (stream->codecpar->width, stream->codecpar->height);
        var aspect = ffmpeg.av_guess_sample_aspect_ratio(_context, stream, null);
        if (aspect.num > 0 && aspect.den > 0 && aspect.num != aspect.den)
        {
            width = Math.Max(1, (int)Math.Round(width * ffmpeg.av_q2d(aspect)));
        }

        return QuarterTurns(stream) % 2 == 0 ? (width, height) : (height, width);
    }

    /// <summary>
    /// Where the time of an audio stream starts: with the first picture when the file has video, so that a sound stored
    /// to start before or after it stays in sync, and with its own first sample otherwise.
    /// </summary>
    public long AudioOrigin(int index)
    {
        var stream = _context->streams[index];
        var own = stream->start_time != ffmpeg.AV_NOPTS_VALUE ? stream->start_time : 0;
        var videoIndex = ffmpeg.av_find_best_stream(_context, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
        if (videoIndex < 0 || stream->start_time == ffmpeg.AV_NOPTS_VALUE)
        {
            return own;
        }

        var video = _context->streams[videoIndex];
        if ((video->disposition & ffmpeg.AV_DISPOSITION_ATTACHED_PIC) != 0 || video->start_time == ffmpeg.AV_NOPTS_VALUE)
        {
            return own;
        }

        // Below a millisecond it is only the rounding of the container's clock.
        var picture = ffmpeg.av_rescale_q(video->start_time, video->time_base, stream->time_base);
        return Math.Abs((own - picture) * ffmpeg.av_q2d(stream->time_base)) > 0.001 ? picture : own;
    }

    public AudioStreamInfo AudioInfo(int index)
    {
        var stream = _context->streams[index];
        var parameters = stream->codecpar;
        return new AudioStreamInfo(
            index,
            ffmpeg.avcodec_get_name(parameters->codec_id),
            parameters->sample_rate,
            parameters->ch_layout.nb_channels,
            StreamDuration(stream));
    }

    public void Dispose()
    {
        if (_context is not null)
        {
            var context = _context;
            ffmpeg.avformat_close_input(&context);
            _context = null;
        }
    }

    internal static MediaTime ToTime(long timestamp, AVRational timeBase) =>
        MediaTime.FromRational(timestamp, timeBase.num, timeBase.den);

    private static MediaTime StreamDuration(AVStream* stream) =>
        stream->duration > 0 ? ToTime(stream->duration, stream->time_base) : MediaTime.Zero;
}
