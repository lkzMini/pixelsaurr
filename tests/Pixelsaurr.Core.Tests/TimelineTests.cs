using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Tests;

public class MediaTimeTests
{
    [Theory]
    [InlineData(24, 1)]
    [InlineData(25, 1)]
    [InlineData(30, 1)]
    [InlineData(50, 1)]
    [InlineData(60, 1)]
    [InlineData(24000, 1001)]
    [InlineData(30000, 1001)]
    [InlineData(60000, 1001)]
    public void Standard_frame_rates_fall_on_whole_ticks_and_round_trip(int numerator, int denominator)
    {
        var rate = new FrameRate(numerator, denominator);

        Assert.True(rate.IsExact);
        foreach (var frame in new long[] { 0, 1, 2, 29, 30, 1001, 107_999, 1_000_000 })
        {
            var time = rate.FrameToTime(frame);
            Assert.Equal(frame, rate.TimeToFrame(time));
            Assert.Equal(frame - 1, rate.TimeToFrame(time - new MediaTime(1)));
            Assert.Equal(time, rate.SnapToFrame(time));
        }

        Assert.Equal(rate.FrameDuration * 1000, rate.FrameToTime(1000));
    }

    [Fact]
    public void Rational_conversion_is_exact_for_stream_time_bases()
    {
        Assert.Equal(new MediaTime(MediaTime.TicksPerSecond), MediaTime.FromRational(15360, 1, 15360));
        Assert.Equal(FrameRate.Fps30.FrameToTime(3), MediaTime.FromRational(3, 1, 30));
        Assert.Equal(30030, FrameRate.Fps2997.FrameToTime(30).ToRational(1, 30000));
        Assert.Equal(90_000, new MediaTime(MediaTime.TicksPerSecond).ToRational(1, 90_000));
    }

    [Theory]
    [InlineData(29.97, 30000, 1001)]
    [InlineData(23.976, 24000, 1001)]
    [InlineData(30.0, 30, 1)]
    [InlineData(12.5, 25, 2)]
    public void Frame_rate_from_double_maps_to_exact_fractions(double value, int numerator, int denominator)
    {
        Assert.Equal(new FrameRate(numerator, denominator), FrameRate.FromDouble(value));
    }

    [Fact]
    public void Timecode_counts_frames_at_the_nominal_rate()
    {
        Assert.Equal("00:01:01:05", FrameRate.Fps30.Timecode(FrameRate.Fps30.FrameToTime(61 * 30 + 5)));
        Assert.Equal("00:00:00:00", FrameRate.Fps2997.Timecode(MediaTime.Zero));
    }
}

public class TimelineEditorTests
{
    private static readonly FrameRate Rate = FrameRate.Fps30;
    private static readonly MediaTime Frame = Rate.FrameDuration;

    private static (VideoDocument Document, MediaReference Video, MediaReference Audio, MediaReference Still) NewDocument(FrameRate? rate = null)
    {
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, rate ?? Rate), "V1", "A1");
        var video = new MediaReference(MediaKind.Video, "/clip.mp4", properties: new MediaProperties(
            Frame * 300, "mov", new VideoStreamProperties("h264", 1920, 1080, Rate), new AudioStreamProperties("aac", 48000, 2)));
        var audio = new MediaReference(MediaKind.Audio, "/song.mp3", properties: new MediaProperties(Frame * 600, "mp3", null, new AudioStreamProperties("mp3", 44100, 2)));
        var still = new MediaReference(MediaKind.Image, "/photo.jpg", properties: new MediaProperties(MediaReference.DefaultStillDuration, "image", new VideoStreamProperties("jpg", 4000, 3000, Rate), null));
        document.Media.Add(video);
        document.Media.Add(audio);
        document.Media.Add(still);
        return (document, video, audio, still);
    }

    private static void Apply(VideoDocument document, TimelineEdit edit) => new TimelineEditCommand(document, edit, "test").Execute();

    [Fact]
    public void Appending_a_video_never_overlaps_audio_already_on_the_track()
    {
        var (document, video, audio, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, audio));

        Apply(document, TimelineEditor.AddMedia(document, video));

        var clips = document.Tracks[1].Clips;
        Assert.Equal(2, clips.Length);
        Assert.Equal(clips[0].End, clips[1].Start);
        Assert.Equal(clips[1].Start, Assert.Single(document.Tracks[0].Clips).Start);
    }

    [Fact]
    public void A_recording_replaces_only_what_it_overlaps_and_unlinks_the_cut_clip()
    {
        var (document, video, audio, _) = NewDocument();
        var track = document.Tracks[1];
        Apply(document, TimelineEditor.AddMedia(document, video));
        var linked = Assert.Single(track.Clips);

        Apply(document, TimelineEditor.PlaceRecording(document, audio.Id, track, Frame * 100, Frame * 50));

        Assert.Equal(
            [(Frame * 0, Frame * 100), (Frame * 100, Frame * 50), (Frame * 150, Frame * 150)],
            track.Clips.Select(c => (c.Start, c.Duration)));
        Assert.Equal((linked.Id, Frame * 150), (track.Clips[0].Id, track.Clips[2].SourceIn));
        Assert.All(track.Clips, c => Assert.Null(c.LinkedClipId));
        var picture = Assert.Single(document.Tracks[0].Clips);
        Assert.Equal((Frame * 300, (Guid?)null), (picture.Duration, picture.LinkedClipId));

        Apply(document, TimelineEditor.PlaceRecording(document, audio.Id, track, Frame * 0, Frame * 400));
        Assert.Equal(Frame * 400, Assert.Single(track.Clips).Duration);
    }

    [Fact]
    public void Adding_a_video_with_sound_creates_linked_video_and_audio_clips()
    {
        var (document, video, _, _) = NewDocument();

        var edit = TimelineEditor.AddMedia(document, video);
        Apply(document, edit);

        var v = Assert.Single(document.Tracks[0].Clips);
        var a = Assert.Single(document.Tracks[1].Clips);
        Assert.Equal(a.Id, v.LinkedClipId);
        Assert.Equal(v.Id, a.LinkedClipId);
        Assert.Equal((MediaTime.Zero, Frame * 300), (v.Start, v.Duration));
        Assert.Equal((v.Start, v.Duration), (a.Start, a.Duration));
    }

    [Fact]
    public void Adding_after_existing_clips_appends_at_the_end_of_the_track_and_a_still_lasts_five_seconds()
    {
        var (document, video, _, still) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));

        Apply(document, TimelineEditor.AddMedia(document, still));

        var clips = document.Tracks[0].Clips;
        Assert.Equal(2, clips.Length);
        Assert.Equal(Frame * 300, clips[1].Start);
        Assert.Equal(new MediaTime(5 * MediaTime.TicksPerSecond), clips[1].Duration);
        Assert.Null(clips[1].LinkedClipId);
    }

    [Fact]
    public void Repeated_splits_never_accumulate_error_and_durations_always_add_up()
    {
        foreach (var rate in new[] { FrameRate.Fps30, FrameRate.Fps2997, FrameRate.Fps23976, FrameRate.Fps5994 })
        {
            var (document, video, _, _) = NewDocument(rate);
            Apply(document, TimelineEditor.AddMedia(document, video));
            var original = document.Tracks[0].Clips[0];
            var frame = rate.FrameDuration;

            // 200 splits at a mix of exact frames and arbitrary in-between times, all snapped by the editor.
            var rng = new Random(11);
            for (var i = 0; i < 200; i++)
            {
                var at = MediaTime.FromRational(rng.NextInt64(1, original.Duration.Ticks), 1, MediaTime.TicksPerSecond);
                Apply(document, TimelineEditor.Split(document, at));
            }

            foreach (var track in document.Tracks)
            {
                var clips = track.Clips;
                Assert.True(clips.Length > 100);
                Assert.Equal(MediaTime.Zero, clips[0].Start);
                for (var i = 0; i < clips.Length; i++)
                {
                    Assert.Equal(rate.SnapToFrame(clips[i].Start), clips[i].Start);
                    Assert.Equal(rate.SnapToFrame(clips[i].Duration), clips[i].Duration);
                    Assert.True(clips[i].Duration >= frame);
                    Assert.Equal(clips[i].Start, clips[i].SourceIn);
                    if (i > 0)
                    {
                        Assert.Equal(clips[i - 1].End, clips[i].Start);
                    }
                }

                Assert.Equal(original.Duration, clips[^1].End);
                Assert.Equal(original.Duration, clips.Aggregate(MediaTime.Zero, (sum, c) => sum + c.Duration));
            }
        }
    }

    [Fact]
    public void Split_cuts_linked_clips_together_and_relinks_the_halves()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));

        Apply(document, TimelineEditor.Split(document, Frame * 100));

        var v = document.Tracks[0].Clips;
        var a = document.Tracks[1].Clips;
        Assert.Equal(2, v.Length);
        Assert.Equal(2, a.Length);
        Assert.Equal(a[0].Id, v[0].LinkedClipId);
        Assert.Equal(a[1].Id, v[1].LinkedClipId);
        Assert.Equal(v[1].Id, a[1].LinkedClipId);
        Assert.Equal(Frame * 100, v[1].SourceIn);
        Assert.Equal(Frame * 200, v[1].Duration);
    }

    [Fact]
    public void Split_at_an_edge_or_outside_does_nothing_and_undo_restores_exactly()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        var before = document.Tracks[0].Clips;

        Assert.True(TimelineEditor.Split(document, MediaTime.Zero).IsEmpty);
        Assert.True(TimelineEditor.Split(document, Frame * 300).IsEmpty);
        Assert.True(TimelineEditor.Split(document, Frame * 999).IsEmpty);

        var command = new TimelineEditCommand(document, TimelineEditor.Split(document, Frame * 10), "split");
        command.Execute();
        command.Undo();
        Assert.Equal(before, document.Tracks[0].Clips);
    }

    [Fact]
    public void Split_only_touches_the_chosen_clips()
    {
        var (document, video, audio, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        Apply(document, TimelineEditor.AddMedia(document, audio, MediaTime.Zero));
        Apply(document, TimelineEditor.SeparateAudio(document, document.Tracks[0].Clips[0].Id));
        var videoClip = document.Tracks[0].Clips[0].Id;

        Apply(document, TimelineEditor.Split(document, Frame * 50, [videoClip]));

        Assert.Equal(2, document.Tracks[0].Clips.Length);
        Assert.All(document.Tracks[1].Clips, c => Assert.Equal(MediaTime.Zero, c.SourceIn));
    }

    [Fact]
    public void Trimming_the_start_moves_source_in_and_stops_at_the_source_and_neighbors()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        Apply(document, TimelineEditor.Split(document, Frame * 100));
        var second = document.Tracks[0].Clips[1];

        Apply(document, TimelineEditor.Trim(document, second.Id, TrimEdge.Start, Frame * 130));

        var trimmed = document.Tracks[0].Clips[1];
        Assert.Equal(Frame * 130, trimmed.Start);
        Assert.Equal(Frame * 130, trimmed.SourceIn);
        Assert.Equal(Frame * 170, trimmed.Duration);
        Assert.Equal(Frame * 130, document.Tracks[1].Clips[1].Start);

        Apply(document, TimelineEditor.Trim(document, trimmed.Id, TrimEdge.Start, Frame * 20));
        Assert.Equal(Frame * 100, document.Tracks[0].Clips[1].Start);
    }

    [Fact]
    public void Trimming_the_end_cannot_pass_the_source_length_and_keeps_at_least_one_frame()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        var clip = document.Tracks[0].Clips[0];

        Apply(document, TimelineEditor.Trim(document, clip.Id, TrimEdge.End, Frame * 1000));
        Assert.Equal(Frame * 300, document.Tracks[0].Clips[0].End);

        Apply(document, TimelineEditor.Trim(document, clip.Id, TrimEdge.End, Frame * 100));
        Assert.Equal(Frame * 100, document.Tracks[0].Clips[0].Duration);
        Assert.Equal(Frame * 100, document.Tracks[1].Clips[0].Duration);

        Apply(document, TimelineEditor.Trim(document, clip.Id, TrimEdge.End, MediaTime.Zero));
        Assert.Equal(Frame, document.Tracks[0].Clips[0].Duration);
    }

    [Fact]
    public void A_still_can_be_stretched_past_its_default_length()
    {
        var (document, _, _, still) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, still));
        var clip = document.Tracks[0].Clips[0];

        Apply(document, TimelineEditor.Trim(document, clip.Id, TrimEdge.End, Frame * 1000));

        Assert.Equal(Frame * 1000, document.Tracks[0].Clips[0].Duration);
    }

    [Fact]
    public void A_title_is_a_still_with_words_that_splits_trims_and_deletes_like_any_clip()
    {
        var (document, _, _, _) = NewDocument();
        var media = new MediaReference(MediaKind.Title, string.Empty);
        document.Media.Add(media);
        var title = new TitleSettings
        {
            Text = "Hello",
            FontFamily = "Arial",
            FontSize = 64,
            Color = new RgbaColor(10, 20, 30),
            Shadow = true,
            Border = true,
            BorderWidth = 4,
            X = 0.25,
            Y = 0.75,
        };
        var track = document.Tracks[0];

        Apply(document, TimelineEditor.AddTitle(document, media.Id, title, track, Frame * 10));

        var clip = Assert.Single(track.Clips);
        Assert.Equal((Frame * 10, MediaTime.Zero, title), (clip.Start, clip.SourceIn, clip.Title));
        Assert.Equal(new MediaTime(5 * MediaTime.TicksPerSecond), clip.Duration);
        Assert.True(media.Exists);
        Assert.Null(media.SourceLength);
        Assert.False(media.HasAudio);

        Apply(document, TimelineEditor.Trim(document, clip.Id, TrimEdge.Start, Frame * 40));
        clip = Assert.Single(track.Clips);
        Assert.Equal((Frame * 40, MediaTime.Zero), (clip.Start, clip.SourceIn));

        Apply(document, TimelineEditor.Trim(document, clip.Id, TrimEdge.End, Frame * 1000));
        clip = Assert.Single(track.Clips);
        Assert.Equal(Frame * 1000 - (Frame * 40), clip.Duration);
        Assert.Equal(MediaTime.Zero, clip.SourceIn);

        Apply(document, TimelineEditor.Split(document, Frame * 200));
        Assert.Equal(2, track.Clips.Length);
        Assert.All(track.Clips, c => Assert.Equal(title, c.Title));

        Apply(document, TimelineEditor.Move(document, [track.Clips[1].Id], Frame * 30).Edit);
        Assert.Equal(Frame * 230, track.Clips[1].Start);

        Apply(document, TimelineEditor.Delete(document, [track.Clips[1].Id], ripple: false));
        Assert.Single(track.Clips);
        Assert.Equal(title, track.Clips[0].Title);
    }

    [Fact]
    public void Move_slides_until_it_meets_a_neighbor_and_never_goes_before_zero()
    {
        var (document, video, _, still) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, still));
        Apply(document, TimelineEditor.AddMedia(document, still, Frame * 400));
        var first = document.Tracks[0].Clips[0];
        var second = document.Tracks[0].Clips[1];

        var (edit, applied) = TimelineEditor.Move(document, [first.Id], Frame * 1000);
        Apply(document, edit);
        Assert.Equal(Frame * (400 - 150), applied);
        Assert.Equal(second.Start - first.Duration, document.Tracks[0].Clips[0].Start);

        (edit, applied) = TimelineEditor.Move(document, [first.Id], -Frame * 5000);
        Apply(document, edit);
        Assert.Equal(MediaTime.Zero, document.Tracks[0].Clips[0].Start);
        _ = video;
    }

    [Fact]
    public void Move_keeps_linked_clips_in_step_and_can_change_track()
    {
        var (document, video, _, _) = NewDocument();
        document.Tracks.Insert(1, new Track(TrackKind.Video, "V2"));
        Apply(document, TimelineEditor.AddMedia(document, video));
        var v = document.Tracks[0].Clips[0];

        var (edit, applied) = TimelineEditor.Move(document, [v.Id], Frame * 40, v.Id, document.Tracks[1]);
        Apply(document, edit);

        Assert.Equal(Frame * 40, applied);
        Assert.Empty(document.Tracks[0].Clips);
        Assert.Equal(Frame * 40, Assert.Single(document.Tracks[1].Clips).Start);
        Assert.Equal(Frame * 40, Assert.Single(document.Tracks[2].Clips).Start);
    }

    [Fact]
    public void Move_onto_an_occupied_spot_of_another_track_is_refused()
    {
        var (document, _, _, still) = NewDocument();
        document.Tracks.Insert(1, new Track(TrackKind.Video, "V2"));
        Apply(document, TimelineEditor.AddMedia(document, still));
        Apply(document, TimelineEditor.AddMedia(document, still, Frame * 200));
        document.Tracks[1].Clips = [document.Tracks[0].Clips[0] with { Id = Guid.NewGuid(), Start = Frame * 10 }];
        var clip = document.Tracks[0].Clips[0];

        var (edit, _) = TimelineEditor.Move(document, [clip.Id], MediaTime.Zero, clip.Id, document.Tracks[1]);

        Assert.True(edit.IsEmpty);
        Assert.Single(document.Tracks[1].Clips);
        Assert.Equal(2, document.Tracks[0].Clips.Length);
    }

    [Fact]
    public void Delete_removes_linked_partners_and_ripple_closes_the_gap()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        Apply(document, TimelineEditor.Split(document, Frame * 100));
        Apply(document, TimelineEditor.Split(document, Frame * 200));
        var middle = document.Tracks[0].Clips[1];

        Apply(document, TimelineEditor.Delete(document, [middle.Id], ripple: true));

        Assert.Equal(2, document.Tracks[0].Clips.Length);
        Assert.Equal(2, document.Tracks[1].Clips.Length);
        Assert.Equal(Frame * 100, document.Tracks[0].Clips[1].Start);
        Assert.Equal(Frame * 100, document.Tracks[1].Clips[1].Start);
        Assert.Equal(Frame * 200, document.Duration);
    }

    [Fact]
    public void Delete_without_ripple_leaves_a_gap()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        Apply(document, TimelineEditor.Split(document, Frame * 100));
        Apply(document, TimelineEditor.Split(document, Frame * 200));

        Apply(document, TimelineEditor.Delete(document, [document.Tracks[0].Clips[1].Id], ripple: false));

        Assert.Equal(Frame * 200, document.Tracks[0].Clips[1].Start);
        Assert.Equal(Frame * 300, document.Duration);
    }

    [Fact]
    public void Separate_audio_unlinks_so_clips_can_be_deleted_independently()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        var v = document.Tracks[0].Clips[0];

        Apply(document, TimelineEditor.SeparateAudio(document, v.Id));
        Assert.Null(document.Tracks[0].Clips[0].LinkedClipId);
        Assert.Null(document.Tracks[1].Clips[0].LinkedClipId);

        Apply(document, TimelineEditor.Delete(document, [v.Id], ripple: false));
        Assert.Empty(document.Tracks[0].Clips);
        Assert.Single(document.Tracks[1].Clips);
        Assert.True(TimelineEditor.SeparateAudio(document, document.Tracks[1].Clips[0].Id).IsEmpty);
    }

    [Fact]
    public void Separate_audio_of_several_clips_unlinks_all_of_them_in_one_step()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        Apply(document, TimelineEditor.Split(document, Frame * 100));

        Apply(document, TimelineEditor.SeparateAudio(document, [.. document.Tracks[0].Clips.Select(c => c.Id)]));

        Assert.All(document.Tracks.SelectMany(t => t.Clips), c => Assert.Null(c.LinkedClipId));
    }

    [Fact]
    public void Clips_moved_together_never_end_up_one_over_the_other()
    {
        var (document, _, _, still) = NewDocument();
        var second = new Track(TrackKind.Video, "V2");
        document.Tracks.Insert(1, second);
        document.Tracks[0].Clips = [new Clip(Guid.NewGuid(), still.Id, Frame * 0, MediaTime.Zero, Frame * 50)];
        second.Clips = [new Clip(Guid.NewGuid(), still.Id, Frame * 20, MediaTime.Zero, Frame * 50)];
        var (lower, upper) = (document.Tracks[0].Clips[0].Id, second.Clips[0].Id);

        Assert.True(TimelineEditor.Move(document, [lower, upper], Frame * 10, lower, second).Edit.IsEmpty);
        Assert.False(TimelineEditor.Move(document, [lower, upper], Frame * 10).Edit.IsEmpty);
    }

    [Fact]
    public void Snapping_aligns_to_the_nearest_point_within_the_threshold()
    {
        var (document, video, _, _) = NewDocument();
        Apply(document, TimelineEditor.AddMedia(document, video));
        var points = TimelineEditor.SnapPoints(document, Frame * 120);

        Assert.Equal(Frame * -1, TimelineEditor.SnapOffset([Frame * 121], points, Frame * 3));
        Assert.Equal(MediaTime.Zero, TimelineEditor.SnapOffset([Frame * 150], points, Frame * 3));
        Assert.Equal(Frame * 2, TimelineEditor.SnapOffset([Frame * 298, Frame * 400], points, Frame * 3));
    }

    [Fact]
    public void Undo_and_redo_through_the_history_restore_the_timeline()
    {
        var (document, video, _, _) = NewDocument();
        document.History.Execute(new TimelineEditCommand(document, TimelineEditor.AddMedia(document, video), "add"));
        document.History.Execute(new TimelineEditCommand(document, TimelineEditor.Split(document, Frame * 100), "split"));
        var raised = 0;
        document.TimelineChanged += (_, _) => raised++;

        document.History.Undo();
        Assert.Single(document.Tracks[0].Clips);
        document.History.Undo();
        Assert.Empty(document.Tracks[0].Clips);
        document.History.Redo();
        document.History.Redo();

        Assert.Equal(2, document.Tracks[0].Clips.Length);
        Assert.Equal(4, raised);
    }
}
