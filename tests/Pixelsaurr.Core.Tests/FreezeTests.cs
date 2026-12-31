using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Tests;

public sealed class FreezeTests
{
    private static MediaTime Seconds(double value) => MediaTime.FromSeconds(value);

    [Fact]
    public void A_frozen_frame_splits_the_video_and_moves_what_follows_while_the_music_goes_on()
    {
        var document = VideoDocument.CreateBlank("t", VideoSettings.Default, "V", "A");
        var media = new MediaReference(MediaKind.Video, "v.mp4", properties: new(
            Seconds(10), "x", new("h264", 320, 240, FrameRate.Fps30), new("aac", 48000, 2)));
        var music = new MediaReference(MediaKind.Audio, "m.wav", properties: new(Seconds(20), "x", null, new("pcm", 48000, 2)));
        document.Media.Add(media);
        document.Media.Add(music);
        new TimelineEditCommand(document, TimelineEditor.AddMedia(document, media), "add").Execute();
        var musicTrack = new Track(TrackKind.Audio, "M") { Clips = [new Clip(Guid.NewGuid(), music.Id, Seconds(0), Seconds(0), Seconds(20))] };
        document.Tracks.Add(musicTrack);
        document.Markers = [new Marker(Seconds(1), "a"), new Marker(Seconds(6), "b")];

        var command = new TimelineEditCommand(document, TimelineEditor.Freeze(document, Seconds(4), Seconds(2)), "freeze");
        command.Execute();

        var video = document.Tracks[0].Clips;
        Assert.Equal([0d, 4, 6], video.Select(c => c.Start.TotalSeconds));
        Assert.Equal([4d, 2, 6], video.Select(c => c.Duration.TotalSeconds));
        Assert.True(video[1].Frozen);
        Assert.Equal(Seconds(4), video[1].ToSourceTime(Seconds(5.5)));
        Assert.Equal(Seconds(4), video[2].SourceIn);
        Assert.Equal([0d, 6], document.Tracks[1].Clips.Select(c => c.Start.TotalSeconds));
        Assert.Equal(video[2].Id, document.Tracks[1].Clips[1].LinkedClipId);
        Assert.Equal(Seconds(20), Assert.Single(musicTrack.Clips).Duration);
        Assert.Equal([1d, 8], document.Markers.Select(m => m.Time.TotalSeconds));

        // A still can be stretched past the end of its file.
        var longer = TimelineEditor.Delete(document, [video[2].Id], ripple: false);
        new TimelineEditCommand(document, longer, "delete").Execute();
        new TimelineEditCommand(document, TimelineEditor.Trim(document, video[1].Id, TrimEdge.End, Seconds(30)), "trim").Execute();
        Assert.Equal(Seconds(26), document.Tracks[0].Clips[1].Duration);
    }
}
