using FFmpeg.AutoGen;

namespace Lienzo.Media;

public sealed record FFmpegVersionInfo(int AvCodecMajor, int AvFormatMajor, int AvUtilMajor, string VersionString);

/// <summary>
/// Locates and loads the shared FFmpeg libraries used for preview decoding.
/// The FFmpeg.AutoGen bindings target one FFmpeg major version; the installed libraries must match it.
/// </summary>
public static class FFmpegLibraries
{
    public const int ExpectedAvCodecMajor = ffmpeg.LIBAVCODEC_VERSION_MAJOR;

    private static readonly string[] LinuxSearchPaths =
    [
        "/usr/lib/x86_64-linux-gnu",
        "/usr/lib64",
        "/usr/lib",
    ];

    public static void Initialize(string? rootPath = null)
    {
        ffmpeg.RootPath = rootPath ?? DefaultRootPath();
    }

    public static unsafe FFmpegVersionInfo GetVersion()
    {
        static int Major(uint version) => (int)(version >> 16);

        return new FFmpegVersionInfo(
            Major(ffmpeg.avcodec_version()),
            Major(ffmpeg.avformat_version()),
            Major(ffmpeg.avutil_version()),
            ffmpeg.av_version_info());
    }

    private static string DefaultRootPath()
    {
        if (OperatingSystem.IsLinux())
        {
            var soName = $"libavcodec.so.{ExpectedAvCodecMajor}";
            return LinuxSearchPaths.FirstOrDefault(dir => File.Exists(Path.Combine(dir, soName))) ?? string.Empty;
        }

        return AppContext.BaseDirectory;
    }
}
