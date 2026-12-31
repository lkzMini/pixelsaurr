using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.Media.Tests;

public class TitleTests
{
    private static readonly FrameRate Rate = FrameRate.Fps25;
    private static readonly MediaTime Frame = Rate.FrameDuration;

    private static MediaTime Frames(int count) => Rate.FrameToTime(count);

    private static PreviewClip TitleClip(Guid id, TitleSettings title, int start = 0, int frames = 50, int fadeIn = 0, int fadeOut = 0) =>
        new(id, Frames(start), MediaTime.Zero, Frames(frames), string.Empty, MediaKind.Title)
        {
            Title = title,
            FadeIn = Frames(fadeIn),
            FadeOut = Frames(fadeOut),
        };

    private static byte[] Solid(int width, int height, byte blue, byte green, byte red)
    {
        var pixels = new byte[width * height * 4];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (blue, green, red, 255);
        }

        return pixels;
    }

    private static double Luma(byte[] pixels)
    {
        double sum = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            sum += pixels[i] + pixels[i + 1] + pixels[i + 2];
        }

        return sum;
    }

    private static int CountBright(byte[] pixels)
    {
        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] + pixels[i + 1] + pixels[i + 2] > 450)
            {
                count++;
            }
        }

        return count;
    }

    [Fact]
    public void Titles_are_overlays_never_the_base_picture_and_stack_bottom_to_top()
    {
        var low = new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, Frames(50), "/clip.mp4", MediaKind.Video);
        var first = TitleClip(Guid.NewGuid(), new TitleSettings { Text = "Lower" });
        var second = TitleClip(Guid.NewGuid(), new TitleSettings { Text = "Upper" }, start: 10);
        var timeline = new PreviewTimeline(320, 180, Rate, [[low], [first], [second]], Frames(50));

        Assert.Same(low, timeline.ClipAt(Frames(20)));
        Assert.Equal(new[] { first.ClipId, second.ClipId }, timeline.TitlesAt(Frames(20)).Select(c => c.ClipId));
        Assert.Equal(new[] { first.ClipId }, timeline.TitlesAt(Frames(5)).Select(c => c.ClipId));
        Assert.Empty(timeline.TitlesAt(Frames(60)));

        var titleOnly = new PreviewTimeline(320, 180, Rate, [[first]], Frames(50));
        Assert.Null(titleOnly.ClipAt(Frames(10)));
        Assert.Single(titleOnly.TitlesAt(Frames(10)));
    }

    [Fact]
    public void A_title_alone_makes_an_opaque_frame_with_its_words_drawn_on_black()
    {
        var title = new TitleSettings { Text = "Hello", FontSize = 64, Color = RgbaColor.White, X = 0.5, Y = 0.5 };
        var clip = TitleClip(Guid.NewGuid(), title);
        var timeline = new PreviewTimeline(320, 180, Rate, [[clip]], Frames(50));
        using var composer = new FrameComposer(new FFmpegMediaBackend(), null, 0);

        var frame = composer.FrameAt(timeline, Frames(10), 320, 180, TestContext.Current.CancellationToken);

        Assert.NotNull(frame);
        Assert.Equal((320, 180, 320 * 4), (frame.Width, frame.Height, frame.Stride));
        Assert.All(Enumerable.Range(0, 320 * 180).Select(i => frame.Pixels[(i * 4) + 3]), alpha => Assert.Equal(255, alpha));
        var bright = CountBright(frame.Pixels);
        Assert.True(bright > 50, $"only {bright} bright pixels");
        Assert.True(bright < 320 * 180 / 4, "the whole frame was painted");
    }

    [Fact]
    public void A_title_over_a_picture_keeps_the_picture_and_only_changes_its_letters()
    {
        var still = new VideoFrame(320, 180, 320 * 4, Solid(320, 180, 200, 100, 30), MediaTime.Zero);
        var background = new PreviewClip(Guid.NewGuid(), MediaTime.Zero, MediaTime.Zero, Frames(50), "/photo.png", MediaKind.Image);
        var title = new TitleSettings { Text = "Hello", FontSize = 48, Color = RgbaColor.White, X = 0.5, Y = 0.5 };
        var clip = TitleClip(Guid.NewGuid(), title);
        var timeline = new PreviewTimeline(320, 180, Rate, [[background], [clip]], Frames(50));
        using var composer = new FrameComposer(new FFmpegMediaBackend(), new FakeStills(still), 0);

        var frame = composer.FrameAt(timeline, Frames(10), 320, 180, TestContext.Current.CancellationToken)!;

        Assert.Equal((byte)200, frame.Pixels[0]);
        Assert.Equal((byte)100, frame.Pixels[1]);
        Assert.Equal((byte)30, frame.Pixels[2]);
        Assert.True(CountBright(frame.Pixels) > 30, "the title was not drawn over the picture");
    }

    [Fact]
    public void A_title_fades_in_and_out_with_its_clip()
    {
        var title = new TitleSettings { Text = "Hello", FontSize = 64, Color = RgbaColor.White, X = 0.5, Y = 0.5 };
        var clip = TitleClip(Guid.NewGuid(), title, frames: 75, fadeIn: 25, fadeOut: 25);
        var timeline = new PreviewTimeline(320, 180, Rate, [[clip]], Frames(75));
        using var composer = new FrameComposer(new FFmpegMediaBackend(), null, 0);
        var token = TestContext.Current.CancellationToken;

        double At(int frame) => Luma(composer.FrameAt(timeline, Frames(frame), 320, 180, token)!.Pixels);

        Assert.Equal(0, At(0));
        var early = At(10);
        var full = At(35);
        var late = At(65);
        Assert.True(early > 0 && early < full * 0.7, $"early {early} full {full}");
        Assert.True(late > 0 && late < full * 0.7, $"late {late} full {full}");
        Assert.Equal(full, At(50));
    }

    [Fact]
    public void A_title_stays_inside_the_project_frame_when_the_output_has_another_shape()
    {
        var title = new TitleSettings { Text = "MMMM", FontSize = 80, Color = RgbaColor.White, X = 0.5, Y = 0.5 };
        var clip = TitleClip(Guid.NewGuid(), title);
        var timeline = new PreviewTimeline(320, 180, Rate, [[clip]], Frames(50));
        using var composer = new FrameComposer(new FFmpegMediaBackend(), null, 0);

        // 16:9 project shown in a portrait box: it fills 180 x 101 in the middle, from y = 109 to 210.
        var frame = composer.FrameAt(timeline, Frames(10), 180, 320, TestContext.Current.CancellationToken)!;
        var pixels = frame.Pixels;
        double sumX = 0, sumY = 0;
        var count = 0;
        for (var y = 0; y < 320; y++)
        {
            for (var x = 0; x < 180; x++)
            {
                var at = ((y * 180) + x) * 4;
                var bright = pixels[at] + pixels[at + 1] + pixels[at + 2];
                if (bright > 450)
                {
                    sumX += x;
                    sumY += y;
                    count++;
                }
                else if (y < 100 || y > 220)
                {
                    Assert.True(bright < 30, $"stray ink at {x},{y}");
                }
            }
        }

        Assert.True(count > 30, "the title was not drawn");
        Assert.InRange(sumX / count, 90 - 15, 90 + 15);
        Assert.InRange(sumY / count, 160 - 25, 160 + 25);
    }

    [Fact]
    public void A_title_pushed_past_the_edge_is_not_drawn_on_the_bars_around_the_project_frame()
    {
        var title = new TitleSettings { Text = "MMMM", FontSize = 80, Color = RgbaColor.White, Shadow = true, X = 0.5, Y = 0 };
        var timeline = new PreviewTimeline(320, 180, Rate, [[TitleClip(Guid.NewGuid(), title)]], Frames(50));
        using var composer = new FrameComposer(new FFmpegMediaBackend(), null, 0);

        // The project fills 180 x 101 in the middle of the box, from y = 109.
        var pixels = composer.FrameAt(timeline, Frames(10), 180, 320, TestContext.Current.CancellationToken)!.Pixels;

        Assert.True(CountBright(pixels) > 10, "the title was not drawn");
        Assert.Equal(0, CountBright(pixels.AsSpan(0, 180 * 109 * 4).ToArray()));
    }

    [Fact]
    public void Export_sources_list_files_and_ignore_titles()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(320, 180, Rate), "V1", "A1");
        var title = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(title);
        var edit = TimelineEditor.AddTitle(document, title.Id, new TitleSettings { Text = "Hi" }, document.Tracks[0], MediaTime.Zero);
        new TimelineEditCommand(document, edit, "title").Execute();
        var source = ExportSource.From(document, AudioTimeline.Empty);

        Assert.Empty(source.Files);

        var photo = new MediaReference(MediaKind.Image, "/photo.png");
        document.Media.Add(photo);
        document.Tracks[0].Clips = [new Clip(Guid.NewGuid(), photo.Id, MediaTime.Zero, MediaTime.Zero, Frames(25)) { Title = null }];
        document.RaiseTimelineChanged();
        Assert.Equal("/photo.png", Assert.Single(ExportSource.From(document, AudioTimeline.Empty).Files));
    }
}
