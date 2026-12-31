using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Tests;

public class TransitionTests
{
    private static readonly FrameRate Rate = FrameRate.Fps30;
    private static readonly MediaTime Frame = Rate.FrameDuration;

    /// <summary>Video clips of 60 and 30 frames that touch, and a third of 90 after a gap.</summary>
    private static (VideoDocument Document, Track Track, Guid A, Guid B, Guid C) NewDocument()
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, Rate), "V1", "A1");
        var media = new MediaReference(MediaKind.Video, "/clip.mp4");
        document.Media.Add(media);
        var a = new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, Frame * 60);
        var b = new Clip(Guid.NewGuid(), media.Id, Frame * 60, MediaTime.Zero, Frame * 30);
        var c = new Clip(Guid.NewGuid(), media.Id, Frame * 120, MediaTime.Zero, Frame * 90);
        var track = document.Tracks[0];
        track.Clips = [a, b, c];
        return (document, track, a.Id, b.Id, c.Id);
    }

    private static TimelineEditCommand Set(VideoDocument document, Guid clip, TransitionEdge edge, TransitionKind kind, int frames)
    {
        var command = new TimelineEditCommand(document, Transitions.Set(document, clip, edge, new Transition(kind, Frame * frames)), "test");
        command.Execute();
        return command;
    }

    [Fact]
    public void A_cut_transition_is_centred_and_belongs_to_the_clip_after_it_from_either_side()
    {
        var (document, track, a, b, _) = NewDocument();

        var command = Set(document, a, TransitionEdge.Out, TransitionKind.CrossDissolve, 15);

        Assert.Equal(TransitionKind.CrossDissolve, track.Clips[1].TransitionIn!.Kind);
        var applied = Assert.Single(Transitions.On(track, Rate));
        Assert.Equal((b, Frame * 53, Frame * 60, Frame * 68), (applied.ClipId, applied.Start, applied.Cut, applied.End));
        Assert.True(applied.IsCut);

        command.Undo();
        Assert.Empty(Transitions.On(track, Rate));
    }

    [Fact]
    public void A_duration_longer_than_the_clips_allow_is_cut_down()
    {
        var (document, track, a, b, _) = NewDocument();

        Set(document, b, TransitionEdge.In, TransitionKind.CrossDissolve, 600);

        var applied = Assert.Single(Transitions.On(track, Rate));
        Assert.Equal(Frame * 60, applied.Duration);
        Assert.Equal(Frame * 60, applied.MaxDuration);
        Assert.Equal(Frame * 60, track.Clips[1].TransitionIn!.Duration);

        // The other end of the short clip now has to share it.
        Set(document, b, TransitionEdge.Out, TransitionKind.FadeBlack, 600);
        Assert.Equal(Frame * 15, Transitions.On(track, Rate).Single(t => t.Edge == TransitionEdge.Out).Duration);
    }

    [Fact]
    public void A_cross_dissolve_needs_two_clips_that_touch_but_fades_work_on_a_free_edge()
    {
        var (document, track, _, b, c) = NewDocument();

        Assert.True(Transitions.Set(document, c, TransitionEdge.In, new Transition(TransitionKind.CrossDissolve, Frame * 15)).IsEmpty);
        Assert.True(Transitions.Set(document, b, TransitionEdge.Out, new Transition(TransitionKind.CrossDissolve, Frame * 15)).IsEmpty);
        Set(document, c, TransitionEdge.In, TransitionKind.FadeWhite, 15);
        Set(document, c, TransitionEdge.Out, TransitionKind.FadeBlack, 30);

        Assert.Equal(
            [(Frame * 120, Frame * 135), (Frame * 180, Frame * 210)],
            Transitions.On(track, Rate).Select(t => (t.Start, t.End)));
    }

    [Fact]
    public void Moving_a_clip_away_drops_its_dissolve_and_undo_brings_it_back()
    {
        var (document, track, _, b, _) = NewDocument();
        Set(document, b, TransitionEdge.In, TransitionKind.CrossDissolve, 10);

        var (edit, _) = TimelineEditor.Move(document, [b], Frame * 5);
        var move = new TimelineEditCommand(document, edit, "move");
        move.Execute();
        Assert.Null(track.Clips[1].TransitionIn);

        move.Undo();
        Assert.NotNull(track.Clips[1].TransitionIn);
    }

    [Fact]
    public void Splitting_keeps_each_transition_on_its_own_end()
    {
        var (document, track, _, _, c) = NewDocument();
        Set(document, c, TransitionEdge.In, TransitionKind.FadeBlack, 10);
        Set(document, c, TransitionEdge.Out, TransitionKind.FadeBlack, 10);

        new TimelineEditCommand(document, TimelineEditor.Split(document, Frame * 150), "split").Execute();

        Assert.NotNull(track.Clips[2].TransitionIn);
        Assert.Null(track.Clips[2].TransitionOut);
        Assert.Null(track.Clips[3].TransitionIn);
        Assert.NotNull(track.Clips[3].TransitionOut);
    }

    [Fact]
    public void Removing_a_transition_and_audio_tracks()
    {
        var (document, track, _, b, _) = NewDocument();
        Set(document, b, TransitionEdge.In, TransitionKind.FadeBlack, 10);

        new TimelineEditCommand(document, Transitions.Set(document, b, TransitionEdge.In, null), "remove").Execute();

        Assert.Empty(Transitions.On(track, Rate));
        Assert.True(Transitions.Set(document, Guid.NewGuid(), TransitionEdge.In, null).IsEmpty);
    }

    [Fact]
    public void Titles_never_take_part_in_transitions()
    {
        var (document, _, _, _, _) = NewDocument();
        var media = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(media);
        var overlay = new Track(TrackKind.Video, "Titles");
        document.Tracks.Insert(1, overlay);
        var title = new TitleSettings { Text = "Hello" };

        new TimelineEditCommand(document, TimelineEditor.AddTitle(document, media.Id, title, overlay, Frame * 10), "title").Execute();

        var clip = Assert.Single(overlay.Clips);
        Assert.Empty(Transitions.On(overlay, Rate));
        Assert.True(Transitions.Set(document, clip.Id, TransitionEdge.In, new Transition(TransitionKind.FadeBlack, Frame * 10)).IsEmpty);
        Assert.True(Transitions.Set(document, clip.Id, TransitionEdge.Out, new Transition(TransitionKind.FadeBlack, Frame * 10)).IsEmpty);
        Assert.Equal(MediaTime.Zero, Transitions.MaxDuration(overlay, clip.Id, TransitionEdge.In, TransitionKind.FadeBlack, Rate));
        Assert.Equal(MediaTime.Zero, Transitions.MaxDuration(overlay, clip.Id, TransitionEdge.Out, TransitionKind.FadeBlack, Rate));
        Assert.Empty(Transitions.On(overlay, Rate));
    }
}
