using Lienzo.Media.FFmpeg;

namespace Lienzo.Media.Tests;

public class FFmpegLibrariesTests
{
    [Fact]
    public void Bundled_ffmpeg_libraries_match_binding_major_version()
    {
        var version = FFmpegLibraries.EnsureLoaded();

        Assert.Equal(FFmpegLibraries.ExpectedAvCodecMajor, version.AvCodecMajor);
        Assert.False(string.IsNullOrEmpty(version.VersionString));
    }

    [Fact]
    public async Task Detects_working_ffmpeg_executable()
    {
        var path = FFmpegExecutable.Detect();

        Assert.NotNull(path);
        var version = await FFmpegExecutable.GetVersionAsync(path, TestContext.Current.CancellationToken);
        Assert.StartsWith("ffmpeg version", version, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Version_check_rejects_non_ffmpeg_binary()
    {
        var other = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "whoami.exe") : "/bin/true";
        Assert.True(File.Exists(other));

        var version = await FFmpegExecutable.GetVersionAsync(other, TestContext.Current.CancellationToken);

        Assert.Null(version);
    }
}
