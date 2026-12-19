namespace Lienzo.Media.Tests;

public class FFmpegLibrariesTests
{
    [Fact]
    public void Installed_ffmpeg_matches_binding_major_version()
    {
        FFmpegLibraries.Initialize();

        var version = FFmpegLibraries.GetVersion();

        Assert.Equal(FFmpegLibraries.ExpectedAvCodecMajor, version.AvCodecMajor);
        Assert.False(string.IsNullOrEmpty(version.VersionString));
    }
}
