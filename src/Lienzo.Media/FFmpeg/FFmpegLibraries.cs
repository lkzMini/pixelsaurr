using FFmpeg.AutoGen;

namespace Lienzo.Media.FFmpeg;

public sealed record FFmpegVersionInfo(int AvCodecMajor, int AvFormatMajor, int AvUtilMajor, string VersionString);

/// <summary>
/// Locates and loads the shared FFmpeg libraries. Loading happens once, on first use, never at app startup.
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

    private static readonly Lock InitLock = new();
    private static FFmpegVersionInfo? _loaded;

    /// <summary>Loads the libraries (first call only) and checks their version.</summary>
    /// <exception cref="MediaException">With <see cref="MediaError.BackendUnavailable"/> if they are missing or mismatched.</exception>
    public static FFmpegVersionInfo EnsureLoaded(string? rootPath = null)
    {
        lock (InitLock)
        {
            if (_loaded is not null)
            {
                return _loaded;
            }

            var root = rootPath ?? DefaultRootPath();
            ffmpeg.RootPath = root;

            FFmpegVersionInfo version;
            try
            {
                version = ReadVersion();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or NotSupportedException)
            {
                throw new MediaException(
                    MediaError.BackendUnavailable,
                    $"FFmpeg {ExpectedAvCodecMajor}.x shared libraries (libavcodec {ExpectedAvCodecMajor}) not found in '{root}'.",
                    ex);
            }

            if (version.AvCodecMajor != ExpectedAvCodecMajor)
            {
                throw new MediaException(
                    MediaError.BackendUnavailable,
                    $"Installed libavcodec major version is {version.AvCodecMajor}, but the bindings require {ExpectedAvCodecMajor}.");
            }

            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_ERROR);
            _loaded = version;
            return version;
        }
    }

    internal static unsafe string ErrorText(int errorCode)
    {
        const int bufferSize = 256;
        var buffer = stackalloc byte[bufferSize];
        ffmpeg.av_strerror(errorCode, buffer, bufferSize);
        return System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)buffer) ?? $"error {errorCode}";
    }

    private static FFmpegVersionInfo ReadVersion()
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
