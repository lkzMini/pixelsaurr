using FFmpeg.AutoGen;
using Lienzo.Core.Timeline;

namespace Lienzo.Media.FFmpeg;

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
        return new VideoStreamInfo(
            index,
            ffmpeg.avcodec_get_name(parameters->codec_id),
            parameters->width,
            parameters->height,
            frameRate,
            StreamDuration(stream),
            variable);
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
