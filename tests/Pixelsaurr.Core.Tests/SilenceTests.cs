using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Tests;

public sealed class SilenceTests
{
    private static float[] Levels(params (double Seconds, float Decibels)[] parts) =>
        [.. parts.SelectMany(p => Enumerable.Repeat(p.Decibels, (int)Math.Round(p.Seconds * Silences.StepsPerSecond)))];

    private static MediaTime Seconds(double value) => MediaTime.FromSeconds(value);

    [Fact]
    public void Pauses_are_found_with_a_margin_around_the_words()
    {
        var levels = Levels((1, -20), (2, -60), (1, -20), (0.3, -60), (1, -20));

        var found = Silences.Find(levels, 0.5, 0.6);

        var (start, end) = Assert.Single(found);
        Assert.Equal(1 + Silences.PaddingSeconds, start, 3);
        Assert.Equal(3 - Silences.PaddingSeconds, end, 3);
    }

    [Fact]
    public void A_click_inside_a_pause_does_not_split_it_and_the_ends_keep_no_margin()
    {
        var levels = Levels((1, Silences.Nothing), (0.05, -20), (1, Silences.Nothing), (2, -18), (1, Silences.Nothing));

        var found = Silences.Find(levels, 0.5, 0.6);

        Assert.Equal(2, found.Count);
        Assert.Equal(0, found[0].Start);
        Assert.Equal(levels.Length / (double)Silences.StepsPerSecond, found[1].End, 3);
    }

    [Fact]
    public void Sensitivity_decides_whether_low_noise_is_a_pause()
    {
        // Speech, a truly quiet moment and then breathing 20 dB under the speech.
        var levels = Levels((2, -20), (2, -70), (2, -45), (2, -20));

        var low = Silences.Find(levels, 0, 0.6);
        var high = Silences.Find(levels, 1, 0.6);

        Assert.True(Assert.Single(low).End < 4);
        Assert.True(Assert.Single(high).End > 5);
    }

    [Fact]
    public void Without_speech_nothing_is_cut()
    {
        Assert.Empty(Silences.Find(Levels((5, Silences.Nothing)), 0.5, 0.6));
        Assert.Empty(Silences.Find(Levels((5, -70)), 1, 0.6));
        Assert.Empty(Silences.Speech(Levels((5, -70))));
    }

    [Fact]
    public void Speech_keeps_short_breaths_inside()
    {
        var levels = Levels((1, -70), (1, -20), (0.3, -70), (1, -20), (2, -70));

        var (start, end) = Assert.Single(Silences.Speech(levels));
        Assert.Equal(1, start, 3);
        Assert.Equal(3.3, end, 3);
    }

    [Fact]
    public void Cutting_closes_the_gaps_keeps_titles_in_their_moment_and_does_not_chop_the_music()
    {
        var document = VideoDocument.CreateBlank("t", VideoSettings.Default, "V", "A");
        var video = new MediaReference(MediaKind.Video, "v.mp4", properties: Properties(10));
        var music = new MediaReference(MediaKind.Audio, "m.wav", properties: Properties(10));
        var title = new MediaReference(MediaKind.Title, string.Empty);
        foreach (var media in new[] { video, music, title })
        {
            document.Media.Add(media);
        }

        var titles = new Track(TrackKind.Video, "T");
        var musicTrack = new Track(TrackKind.Audio, "M");
        document.Tracks.Insert(1, titles);
        document.Tracks.Add(musicTrack);
        var videoId = Guid.NewGuid();
        var voiceId = Guid.NewGuid();
        var voice = document.Tracks.First(t => t.Kind == TrackKind.Audio);
        document.Tracks[0].Clips = [new Clip(videoId, video.Id, Seconds(0), Seconds(0), Seconds(10)) { LinkedClipId = voiceId }];
        voice.Clips = [new Clip(voiceId, video.Id, Seconds(0), Seconds(0), Seconds(10)) { LinkedClipId = videoId }];
        titles.Clips = [new Clip(Guid.NewGuid(), title.Id, Seconds(6), Seconds(0), Seconds(2)) { Title = new TitleSettings { Text = "x" } }];
        musicTrack.Clips = [new Clip(Guid.NewGuid(), music.Id, Seconds(0), Seconds(0), Seconds(10))];

        var edit = TimelineEditor.CutRanges(document, [new TimeRange(Seconds(2), Seconds(4)), new TimeRange(Seconds(7), Seconds(8))], [voice.Id]);
        var command = new TimelineEditCommand(document, edit, "cut");
        command.Execute();

        Assert.Equal(Seconds(7), document.Duration);
        var pieces = document.Tracks[0].Clips;
        Assert.Equal([0d, 2, 5], pieces.Select(c => c.Start.TotalSeconds));
        Assert.Equal([0d, 4, 8], pieces.Select(c => c.SourceIn.TotalSeconds));
        Assert.All(pieces.Zip(voice.Clips), pair =>
        {
            Assert.Equal(pair.Second.Id, pair.First.LinkedClipId);
            Assert.Equal(pair.First.Id, pair.Second.LinkedClipId);
            Assert.Equal((pair.First.Start, pair.First.Duration), (pair.Second.Start, pair.Second.Duration));
        });
        // The title was from second 6 to 8 of the original: it starts at the same moment of the picture and loses what was cut.
        var carried = Assert.Single(titles.Clips);
        Assert.Equal((Seconds(4), Seconds(1)), (carried.Start, carried.Duration));
        var song = Assert.Single(musicTrack.Clips);
        Assert.Equal((Seconds(0), Seconds(0), Seconds(7)), (song.Start, song.SourceIn, song.Duration));

        command.Undo();
        Assert.Equal(Seconds(10), document.Duration);
        Assert.Single(document.Tracks[0].Clips);
    }

    private static MediaProperties Properties(double seconds) =>
        new(Seconds(seconds), "x", new VideoStreamProperties("h264", 320, 240, FrameRate.Fps30), new AudioStreamProperties("aac", 48000, 2));
}
