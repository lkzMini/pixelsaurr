using FFmpeg.AutoGen;

namespace Pixelsaurr.Media.FFmpeg;

public sealed record FFmpegVersionInfo(int AvCodecMajor, int AvFormatMajor, int AvUtilMajor, string VersionString);

/// <summary>
/// Loads the LGPL shared FFmpeg libraries bundled with the app (the "ffmpeg" folder next to the executable; see
/// docs/DECISIONS.md D-002). The system's FFmpeg is never used for decoding. Loading happens once, on first use.
/// The FFmpeg.AutoGen bindings target one FFmpeg major version; the bundled libraries must match it.
/// </summary>
public static class FFmpegLibraries
{
    public const int ExpectedAvCodecMajor = ffmpeg.LIBAVCODEC_VERSION_MAJOR;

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
                    $"Bundled FFmpeg shared libraries (libavcodec {ExpectedAvCodecMajor}) not found in '{root}'. Run tools/fetch-ffmpeg.",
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

    /// <summary>
    /// Whether VAAPI decoding can be tried. The bundled libraries call libva through lazy trampolines that abort the whole process
    /// (not an exception) when a symbol is missing, so the system libva is checked first: the bundled build needs
    /// <c>vaMapBuffer2</c> (libva 2.21 or newer; Linux Mint 22 ships 2.20).
    /// </summary>
    public static bool IsVaapiUsable { get; } = DetectVaapi();

    private static bool DetectVaapi()
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/dev/dri"))
        {
            return false;
        }

        if (!System.Runtime.InteropServices.NativeLibrary.TryLoad("libva.so.2", out var va)
            || !System.Runtime.InteropServices.NativeLibrary.TryLoad("libva-drm.so.2", out var vaDrm))
        {
            return false;
        }

        var hasSymbol = System.Runtime.InteropServices.NativeLibrary.TryGetExport(va, "vaMapBuffer2", out _);
        System.Runtime.InteropServices.NativeLibrary.Free(va);
        System.Runtime.InteropServices.NativeLibrary.Free(vaDrm);
        return hasSymbol;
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

    private static string DefaultRootPath() => Path.Combine(AppContext.BaseDirectory, "ffmpeg");
}
