using FFmpeg.AutoGen;

namespace Pixelsaurr.Media.FFmpeg;

/// <summary>
/// Turns BGRA pictures into what a video file holds: YUV 4:2:0 in the colours of HD (BT.709 at video levels). Done here
/// and not by the encoder process, which then has less than half the data to receive.
/// </summary>
internal sealed unsafe class VideoColors : IDisposable
{
    private const int Bicubic = 4;
    private const int FullChromaInterpolation = 0x2000;
    private const int AccurateRounding = 0x40000;

    private readonly int _width;
    private readonly int _height;
    private SwsContext* _scaler;

    /// <param name="width">Even, like <paramref name="height"/>.</param>
    public VideoColors(int width, int height)
    {
        FFmpegLibraries.EnsureLoaded();
        (_width, _height) = (width, height);
        _scaler = ffmpeg.sws_getContext(
            width, height, AVPixelFormat.AV_PIX_FMT_BGR0, width, height, AVPixelFormat.AV_PIX_FMT_YUV420P,
            Bicubic | FullChromaInterpolation | AccurateRounding, null, null, null);
        if (_scaler is null)
        {
            throw new MediaException(MediaError.BackendUnavailable, $"no converter for {width}x{height}");
        }

        var coefficients = *(int_array4*)ffmpeg.sws_getCoefficients(ffmpeg.SWS_CS_ITU709);
        const int Unchanged = 1 << 16;
        ffmpeg.sws_setColorspaceDetails(_scaler, in coefficients, 1, in coefficients, 0, 0, Unchanged, Unchanged);
    }

    public int ByteCount => _width * _height * 3 / 2;

    /// <summary>Converts a picture of exactly this size, without padding at the end of its rows.</summary>
    public void Convert(byte[] bgra, byte[] yuv)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(bgra.Length, _width * _height * 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(yuv.Length, ByteCount);
        fixed (byte* source = bgra)
        fixed (byte* target = yuv)
        {
            var luma = _width * _height;
            byte*[] from = [source, null, null, null];
            int[] fromStride = [_width * 4, 0, 0, 0];
            byte*[] to = [target, target + luma, target + luma + (luma / 4), null];
            int[] toStride = [_width, _width / 2, _width / 2, 0];
            ffmpeg.sws_scale(_scaler, from, fromStride, 0, _height, to, toStride);
        }
    }

    public void Dispose()
    {
        ffmpeg.sws_freeContext(_scaler);
        _scaler = null;
    }
}
