using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Tests;

public sealed class SpeedTests
{
    private const double Tone = 220;

    /// <summary>Ten seconds of a pure tone.</summary>
    private sealed class Sine : IAudioDecoder
    {
        public AudioStreamInfo Stream => new(0, "x", AudioFormat.SampleRate, 2, MediaTime.FromSeconds(10));

        public int SampleRate => AudioFormat.SampleRate;

        public int Channels => AudioFormat.Channels;

        public AudioBlock? ReadNext(CancellationToken cancellationToken = default) => null;

        public AudioBlock? ReadAt(MediaTime position, CancellationToken cancellationToken = default)
        {
            var start = position.ToRational(1, SampleRate);
            var frames = (int)Math.Min(1000, 10 * SampleRate - start);
            if (frames <= 0)
            {
                return null;
            }

            var samples = new float[frames * Channels];
            for (var i = 0; i < frames; i++)
            {
                samples[2 * i] = samples[2 * i + 1] = (float)(0.5 * Math.Sin(2 * Math.PI * Tone * (start + i) / SampleRate));
            }

            return new AudioBlock(position, SampleRate, Channels, samples);
        }

        public void Dispose()
        {
        }
    }

    private static List<float> Read(IAudioDecoder decoder, long from, int frames)
    {
        var result = new List<float>();
        while (result.Count < frames && decoder.ReadAt(MediaTime.FromRational(from + result.Count, 1, AudioFormat.SampleRate)) is { } block)
        {
            result.AddRange(Enumerable.Range(0, block.FrameCount).Select(i => block.Samples[2 * i]).Take(frames - result.Count));
        }

        return result;
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void The_pitch_stays_and_the_length_changes(double speed)
    {
        using var stretched = new StretchedAudioDecoder(new Sine(), speed);

        var samples = Read(stretched, 0, 20 * AudioFormat.SampleRate);

        Assert.InRange(samples.Count / (double)AudioFormat.SampleRate, 10 / speed - 0.05, 10 / speed + 0.05);
        var second = samples.Skip(AudioFormat.SampleRate).Take(AudioFormat.SampleRate).ToList();
        var crossings = second.Zip(second.Skip(1)).Count(p => p.First < 0 && p.Second >= 0);
        Assert.InRange(crossings, Tone - 4, Tone + 4);
        Assert.InRange(second.Max(), 0.45f, 0.55f);
    }

    [Fact]
    public void Reading_from_the_middle_hears_the_same_as_reading_from_the_start()
    {
        using var whole = new StretchedAudioDecoder(new Sine(), 1.3);
        using var jumping = new StretchedAudioDecoder(new Sine(), 1.3);

        var all = Read(whole, 0, 4 * AudioFormat.SampleRate);
        var part = Read(jumping, 123_457, 5000);

        Assert.Equal(all.Skip(123_457).Take(5000), part);
    }

    [Fact]
    public void A_faster_clip_is_shorter_moves_what_follows_and_reads_the_same_part_of_the_file()
    {
        var document = VideoDocument.CreateBlank("t", VideoSettings.Default, "V", "A");
        var media = new MediaReference(MediaKind.Video, "v.mp4", properties: new(
            MediaTime.FromSeconds(10), "x", new("h264", 320, 240, FrameRate.Fps30), new("aac", 48000, 2)));
        document.Media.Add(media);
        new TimelineEditCommand(document, TimelineEditor.AddMedia(document, media), "add").Execute();
        new TimelineEditCommand(document, TimelineEditor.AddMedia(document, media), "add").Execute();
        var first = document.Tracks[0].Clips[0];

        var edit = new TimelineEditCommand(document, TimelineEditor.SetSpeed(document, first.Id, 2), "speed");
        edit.Execute();

        foreach (var track in document.Tracks)
        {
            Assert.Equal([0d, 5], track.Clips.Select(c => c.Start.TotalSeconds));
            Assert.Equal([5d, 10], track.Clips.Select(c => c.Duration.TotalSeconds));
            Assert.Equal(10, track.Clips[0].SourceOut.TotalSeconds, 3);
        }

        new TimelineEditCommand(document, TimelineEditor.Split(document, MediaTime.FromSeconds(2)), "split").Execute();
        Assert.Equal(4, document.Tracks[0].Clips[1].SourceIn.TotalSeconds, 3);
    }
}
