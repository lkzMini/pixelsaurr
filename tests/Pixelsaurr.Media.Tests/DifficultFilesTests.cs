using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.Media.Tests;

/// <summary>Files that are not as tidy as the ones a video editor writes: phone recordings, damaged files, odd streams.</summary>
public sealed class DifficultFilesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pixelsaurr-difficult-" + Guid.NewGuid().ToString("N"));
    private readonly FFmpegMediaBackend _backend = new();

    public DifficultFilesTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Make(string name, string arguments)
    {
        var path = Path.Combine(_directory, name);
        SampleMedia.Run($"{arguments} \"{path}\"");
        return path;
    }

    private VideoFrame FirstFrame(string path)
    {
        using var decoder = _backend.OpenVideo(path, new VideoDecodeOptions());
        return decoder.FrameAt(MediaTime.Zero, TestContext.Current.CancellationToken)!;
    }

    private static (int Red, int Green, int Blue) Pixel(VideoFrame frame, double x, double y)
    {
        var at = ((int)(frame.Height * y) * frame.Stride) + ((int)(frame.Width * x) * 4);
        return (frame.Pixels[at + 2], frame.Pixels[at + 1], frame.Pixels[at]);
    }

    private static void AssertColor((int Red, int Green, int Blue) expected, (int Red, int Green, int Blue) actual, int tolerance = 6)
    {
        Assert.InRange(actual.Red, expected.Red - tolerance, expected.Red + tolerance);
        Assert.InRange(actual.Green, expected.Green - tolerance, expected.Green + tolerance);
        Assert.InRange(actual.Blue, expected.Blue - tolerance, expected.Blue + tolerance);
    }

    private float[] AllSamples(string path)
    {
        using var decoder = _backend.OpenAudio(path);
        var samples = new List<float>();
        while (decoder.ReadNext(TestContext.Current.CancellationToken) is { } block)
        {
            samples.AddRange(block.Samples);
        }

        return [.. samples];
    }

    private static float Loudest(float[] samples, double fromSeconds, double toSeconds) =>
        samples[((int)(fromSeconds * 48000) * 2)..((int)(toSeconds * 48000) * 2)].Max(Math.Abs);

    [Theory]
    [InlineData("1280x720", "bt709", "tv")]
    [InlineData("320x240", "smpte170m", "tv")]
    [InlineData("320x240", "bt709", "pc")]
    public void Colours_follow_the_way_the_file_stores_them(string size, string matrix, string range)
    {
        var path = Make("colour.mp4", $"-f lavfi -i color=c=0xD03060:size={size}:rate=25:duration=0.2 -vf scale=out_color_matrix={matrix}:out_range={range},format=yuv420p "
            + $"-colorspace {matrix} -color_range {range} -c:v libx264 -crf 5");

        AssertColor((0xD0, 0x30, 0x60), Pixel(FirstFrame(path), 0.5, 0.5));
    }

    [Fact]
    public void An_hd_file_that_does_not_say_its_colours_is_read_as_hd()
    {
        var path = Make("untagged.avi", "-f lavfi -i color=c=0xD03060:size=1280x720:rate=25:duration=0.2 -vf scale=out_color_matrix=bt709:out_range=tv,format=yuv420p,setparams=colorspace=unknown -c:v rawvideo");

        AssertColor((0xD0, 0x30, 0x60), Pixel(FirstFrame(path), 0.5, 0.5));
    }

    [Theory]
    [InlineData(90, 0.25, 0.75)]
    [InlineData(180, 0.75, 0.75)]
    [InlineData(270, 0.75, 0.25)]
    public void A_phone_video_recorded_sideways_shows_upright(int counterclockwise, double x, double y)
    {
        // Red at the top left corner of the picture as stored.
        var stored = Make("stored.mp4", "-f lavfi -i color=c=blue:size=320x240:rate=25:duration=0.4 -vf drawbox=0:0:160:120:red:fill -c:v libx264 -pix_fmt yuv420p");
        var path = Path.Combine(_directory, "turned.mp4");
        SampleMedia.Run($"-display_rotation {counterclockwise} -i \"{stored}\" -c copy \"{path}\"");

        var info = Assert.Single(_backend.Probe(path).VideoStreams);
        var frame = FirstFrame(path);

        Assert.Equal(counterclockwise == 180 ? (320, 240) : (240, 320), (info.Width, info.Height));
        Assert.Equal((info.Width, info.Height), (frame.Width, frame.Height));
        Assert.InRange(Pixel(frame, x, y).Red, 200, 255);
        Assert.InRange(Pixel(frame, 1 - x, 1 - y).Red, 0, 50);
    }

    [Fact]
    public void Pixels_that_are_not_square_are_shown_with_their_shape()
    {
        var path = Make("wide.mp4", "-f lavfi -i testsrc=size=320x240:rate=25:duration=0.2 -vf setsar=2 -c:v libx264 -pix_fmt yuv420p");

        var frame = FirstFrame(path);

        Assert.Equal((640, 240), (frame.Width, frame.Height));
        Assert.Equal(640, Assert.Single(_backend.Probe(path).VideoStreams).Width);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(-0.5)]
    public void Sound_that_starts_apart_from_the_picture_stays_in_sync(double offset)
    {
        // A second of silence and then a tone, stored to start half a second after (or before) the picture.
        var (picture, sound) = offset > 0 ? (0.0, offset) : (-offset, 0.0);
        var path = Make("offset.mkv", string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"-itsoffset {picture} -f lavfi -i testsrc=size=320x240:rate=25:duration=3 -itsoffset {sound} -f lavfi -i \"sine=frequency=440:duration=3:sample_rate=48000,volume=0:enable='lt(t,1)'\" -map 0:v -map 1:a -c:v libx264 -pix_fmt yuv420p -c:a pcm_s16le"));

        var samples = AllSamples(path);

        Assert.Equal(0, Loudest(samples, 0, 1 + offset - 0.05));
        Assert.InRange(Loudest(samples, 1 + offset + 0.05, 1 + offset + 0.2), 0.05f, 0.2f);
        using var decoder = _backend.OpenAudio(path);
        var end = decoder.ReadAt(MediaTime.FromSeconds(3 + offset - 0.1), TestContext.Current.CancellationToken);
        Assert.InRange(end!.Samples.Max(), 0.05f, 0.2f);
    }

    [Fact]
    public void A_hole_in_the_sound_is_silence_and_what_follows_keeps_its_place()
    {
        var path = Make("hole.mkv", "-f lavfi -i \"sine=frequency=440:duration=3:sample_rate=48000,aselect='not(between(t,1,2))'\" -c:a pcm_s16le");

        var samples = AllSamples(path);

        Assert.InRange(samples.Length / 2 / 48000.0, 2.95, 3.05);
        Assert.Equal(0, Loudest(samples, 1.1, 1.9));
        Assert.InRange(Loudest(samples, 2.1, 2.2), 0.05f, 0.2f);
    }

    [Fact]
    public void A_sound_that_changes_format_halfway_is_read_whole()
    {
        var first = Make("first.mp3", "-f lavfi -i sine=frequency=440:duration=1:sample_rate=48000 -ac 1 -c:a libmp3lame -write_xing 0 -id3v2_version 0");
        var second = Make("second.mp3", "-f lavfi -i sine=frequency=440:duration=1:sample_rate=48000 -ac 2 -c:a libmp3lame -write_xing 0 -id3v2_version 0");
        var path = Path.Combine(_directory, "joined.mp3");
        File.WriteAllBytes(path, [.. File.ReadAllBytes(first), .. File.ReadAllBytes(second)]);

        var samples = AllSamples(path);

        Assert.InRange(samples.Length / 2 / 48000.0, 1.95, 2.15);
        Assert.InRange(Loudest(samples, 0.4, 0.6), 0.05f, 0.2f);
        Assert.InRange(Loudest(samples, 1.4, 1.6), 0.05f, 0.2f);
    }

    [Theory]
    [InlineData("damaged.mp3", "-c:a libmp3lame")]
    [InlineData("damaged.ts", "-c:a aac")]
    [InlineData("damaged.flac", "-c:a flac")]
    public void A_damaged_stretch_of_sound_does_not_lose_the_rest(string name, string codec)
    {
        var path = Make(name, $"-f lavfi -i sine=frequency=440:duration=6:sample_rate=48000 {codec}");
        Damage(path, 0.3, 0.35);

        var samples = AllSamples(path);

        Assert.InRange(samples.Length / 2 / 48000.0, 5, 6.2);
        Assert.InRange(Loudest(samples, 4.5, 4.7), 0.05f, 0.2f);
    }

    [Fact]
    public void A_damaged_stretch_of_video_does_not_lose_the_rest()
    {
        var path = Make("damaged.ts", "-f lavfi -i testsrc=size=320x240:rate=25:duration=6 -c:v libx264 -pix_fmt yuv420p -g 25");
        Damage(path, 0.3, 0.4);

        using var decoder = _backend.OpenVideo(path, new VideoDecodeOptions());
        var frame = decoder.FrameAt(MediaTime.FromSeconds(5), TestContext.Current.CancellationToken);
        for (var n = 0; n < 150; n++)
        {
            Assert.True(decoder.FrameAt(FrameRate.Fps25.FrameToTime(n), TestContext.Current.CancellationToken) is not null, $"frame {n}");
        }

        Assert.InRange(frame!.Timestamp.TotalSeconds, 4.9, 5.1);
    }

    private static void Damage(string path, double from, double to)
    {
        var bytes = File.ReadAllBytes(path);
        var random = new Random(7);
        random.NextBytes(bytes.AsSpan((int)(bytes.Length * from), (int)(bytes.Length * (to - from))));
        File.WriteAllBytes(path, bytes);
    }
}
