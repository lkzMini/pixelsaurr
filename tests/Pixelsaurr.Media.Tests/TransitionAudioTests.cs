using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Tests;

public class TransitionAudioTests
{
    private static readonly FrameRate Rate = FrameRate.Fps30;
    private static readonly MediaTime Frame = Rate.FrameDuration;

    /// <summary>Two linked clips that touch, each showing frames 30–90 of a 120 frame file.</summary>
    private static VideoDocument NewDocument(TransitionKind kind, int sourceIn = 30)
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, Rate), "V1", "A1");
        var media = new MediaReference(MediaKind.Video, "/clip.mp4", properties: new MediaProperties(
            Frame * 120, "mov", new VideoStreamProperties("h264", 1920, 1080, Rate), new AudioStreamProperties("aac", 48000, 2)));
        document.Media.Add(media);
        for (var i = 0; i < 2; i++)
        {
            var video = Guid.NewGuid();
            var audio = Guid.NewGuid();
            var picture = new Clip(video, media.Id, Frame * (60 * i), Frame * sourceIn, Frame * 60) { LinkedClipId = audio };
            document.Tracks[0].Clips = document.Tracks[0].Clips.Add(picture);
            document.Tracks[1].Clips = document.Tracks[1].Clips.Add(picture with { Id = audio, LinkedClipId = video });
        }

        var second = document.Tracks[0].Clips[1].Id;
        new TimelineEditCommand(document, Transitions.Set(document, second, TransitionEdge.In, new Transition(kind, Frame * 10)), "t").Execute();
        return document;
    }

    [Fact]
    public void A_dissolve_overlaps_the_sound_of_the_joined_clips()
    {
        var clips = AudioTimeline.From(NewDocument(TransitionKind.CrossDissolve)).Tracks[0].Clips;

        Assert.Equal((Frame * 65, Frame * 10), (clips[0].Duration, clips[0].FadeOut));
        Assert.Equal((Frame * 55, Frame * 25, Frame * 65, Frame * 10), (clips[1].Start, clips[1].SourceIn, clips[1].Duration, clips[1].FadeIn));
    }

    [Fact]
    public void Without_sound_beyond_the_cut_the_two_fade_one_after_the_other()
    {
        var clips = AudioTimeline.From(NewDocument(TransitionKind.CrossDissolve, sourceIn: 0)).Tracks[0].Clips;

        Assert.Equal((Frame * 60, Frame * 60, Frame * 5), (clips[1].Start, clips[1].Duration, clips[1].FadeIn));
    }

    [Fact]
    public void A_fade_through_black_also_fades_the_sound_without_overlapping_it()
    {
        var clips = AudioTimeline.From(NewDocument(TransitionKind.FadeBlack)).Tracks[0].Clips;

        Assert.Equal((Frame * 60, Frame * 5), (clips[0].Duration, clips[0].FadeOut));
        Assert.Equal((Frame * 60, Frame * 5), (clips[1].Start, clips[1].FadeIn));
    }
}
