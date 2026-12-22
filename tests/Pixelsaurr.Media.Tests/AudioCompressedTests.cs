using System.Diagnostics;
using System.Globalization;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.Media.Tests;

public class AudioCompressedTests(CompressedAudioFixture audio) : IClassFixture<CompressedAudioFixture>
{
    private const int SampleRate = AudioFormat.SampleRate;
    private const double Tolerance = 1e-6;
    private readonly IMediaBackend _backend = new FFmpegMediaBackend();

    public static TheoryData<bool, int> BlockSizes => new()
    {
        { false, 1024 },
        { false, 2048 },
        { true, 1024 },
        { true, 2048 },
    };

    public static TheoryData<bool> Formats => new()
    {
        { false },
        { true },
    };

    [Theory]
    [MemberData(nameof(BlockSizes))]
    public void ReadAt_in_small_blocks_matches_sequential_and_the_ffmpeg_reference(bool mp3, int blockFrames)
    {
        var (path, reference) = Source(mp3);
        var sequential = ReadSequential(path);

        // Newer ffmpeg builds trim the encoder's tail padding from the reference; the bundled libraries keep it.
        const int packetSamples = 1024 * AudioFormat.Channels;
        Assert.InRange(sequential.Length - reference.Length, 0, packetSamples - 1);
        AssertWithin(sequential[..reference.Length], reference);

        var blocked = ReadInBlocks(path, blockFrames, reference.Length / 2);

        AssertWithin(blocked, sequential[..blocked.Length]);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Mixer_in_1024_blocks_matches_the_ffmpeg_reference(bool mp3)
    {
        var (path, reference) = Source(mp3);
        var totalFrames = reference.Length / AudioFormat.Channels;
        var document = VideoDocument.CreateBlank("T", new VideoSettings(1920, 1080, FrameRate.Fps30), "V1", "A1");
        var media = new MediaReference(
            MediaKind.Audio,
            path,
            properties: new MediaProperties(
                At(totalFrames),
                mp3 ? "mp3" : "m4a",
                null,
                new AudioStreamProperties(mp3 ? "mp3" : "aac", SampleRate, AudioFormat.Channels)));
        document.Media.Add(media);
        document.Tracks[1].Clips =
        [
            new Clip(Guid.NewGuid(), media.Id, MediaTime.Zero, MediaTime.Zero, At(totalFrames)) { Volume = 1 },
        ];
        using var mixer = new AudioMixer(AudioTimeline.From(document), _backend.OpenAudio);
        var mixed = new float[totalFrames * AudioFormat.Channels];
        for (long start = 0; start < totalFrames; start += 1024)
        {
            var count = (int)Math.Min(1024, totalFrames - start);
            var block = mixer.Mix(start, count);
            Array.Copy(block.Samples, 0, mixed, start * AudioFormat.Channels, count * AudioFormat.Channels);
        }

        AssertWithin(mixed, reference);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Seeks_at_packet_boundaries_and_between_packets_match_the_ffmpeg_reference(bool mp3)
    {
        var (path, reference) = Source(mp3);
        var totalFrames = reference.Length / AudioFormat.Channels;
        var packet = mp3 ? 1152 : 1024;
        long[] positions =
        [
            packet * 140,
            packet * 120 + packet / 2,
            packet * 100,
            packet * 80 + 137,
            packet * 60,
            packet * 40 + packet / 3,
            packet * 20,
            packet * 10 + 5,
            packet * 2,
            0,
            packet * 130,
        ];
        using var decoder = _backend.OpenAudio(path);

        foreach (var position in positions)
        {
            var time = At(position);
            var block = decoder.ReadAt(time, TestContext.Current.CancellationToken);

            Assert.NotNull(block);
            Assert.Equal(time, block.Timestamp);
            var expected = reference.AsSpan((int)position * AudioFormat.Channels, block.Samples.Length);
            var max = MaxDifference(block.Samples, expected);
            Assert.True(max <= Tolerance, $"seek to {position}: max difference {max.ToString("G9", CultureInfo.InvariantCulture)}");
        }
    }

    private (string Path, float[] Reference) Source(bool mp3) =>
        mp3 ? (audio.Mp3Path, audio.Mp3Reference) : (audio.AacPath, audio.AacReference);

    private float[] ReadSequential(string path)
    {
        using var decoder = _backend.OpenAudio(path);
        var all = new List<float>();
        while (decoder.ReadNext(TestContext.Current.CancellationToken) is { } block)
        {
            all.AddRange(block.Samples);
        }

        return [.. all];
    }

    private float[] ReadInBlocks(string path, int blockFrames, long totalFrames)
    {
        using var decoder = _backend.OpenAudio(path);
        var result = new float[totalFrames * AudioFormat.Channels];
        for (long target = 0; target < totalFrames; target += blockFrames)
        {
            var time = At(target);
            var block = decoder.ReadAt(time, TestContext.Current.CancellationToken);

            Assert.NotNull(block);
            Assert.Equal(time, block.Timestamp);
            var take = (int)Math.Min(Math.Min(blockFrames, block.FrameCount), totalFrames - target);
            Array.Copy(block.Samples, 0, result, target * AudioFormat.Channels, take * AudioFormat.Channels);
        }

        return result;
    }

    private static void AssertWithin(float[] actual, float[] expected)
    {
        Assert.Equal(expected.Length, actual.Length);
        var max = MaxDifference(actual, expected);
        Assert.True(max <= Tolerance, $"max difference {max.ToString("G9", CultureInfo.InvariantCulture)}");
    }

    private static double MaxDifference(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var max = 0.0;
        for (var i = 0; i < a.Length; i++)
        {
            var difference = Math.Abs((double)a[i] - b[i]);
            if (difference > max)
            {
                max = difference;
            }
        }

        return max;
    }

    private static MediaTime At(long samples) => MediaTime.FromRational(samples, 1, SampleRate);
}

/// <summary>Generates short AAC and MP3 files and their decoded reference with the system ffmpeg CLI.</summary>
public sealed class CompressedAudioFixture : IDisposable
{
    private const string Signal = "aevalsrc=0.4*sin(2*PI*440*t)+0.2*sin(2*PI*2200*t)+0.1*sin(2*PI*9000*t)"
        + "|0.3*sin(2*PI*660*t)+0.2*sin(2*PI*3300*t):s=48000:d=4";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "pixelsaurr-audio-" + Guid.NewGuid().ToString("N"));

    public CompressedAudioFixture()
    {
        Directory.CreateDirectory(_directory);
        AacPath = Path.Combine(_directory, "tone.m4a");
        Mp3Path = Path.Combine(_directory, "tone.mp3");
        // PNS noise depends on decoder random state, which intentionally changes after a seek.
        Run($"-f lavfi -i \"{Signal}\" -c:a aac -aac_pns 0 -b:a 192k \"{AacPath}\"");
        Run($"-f lavfi -i \"{Signal}\" -c:a libmp3lame -b:a 192k \"{Mp3Path}\"");
        AacReference = DecodeReference(AacPath, "aac.f32");
        Mp3Reference = DecodeReference(Mp3Path, "mp3.f32");
    }

    public string AacPath { get; }

    public string Mp3Path { get; }

    public float[] AacReference { get; }

    public float[] Mp3Reference { get; }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private float[] DecodeReference(string input, string outputName)
    {
        var output = Path.Combine(_directory, outputName);
        Run($"-i \"{input}\" -vn -f f32le -ar 48000 -ac 2 \"{output}\"");
        var bytes = File.ReadAllBytes(output);
        var samples = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, samples, 0, samples.Length * sizeof(float));
        return samples;
    }

    private static void Run(string arguments)
    {
        var ffmpeg = FFmpegExecutable.Detect() ?? throw new InvalidOperationException("ffmpeg not found in PATH");
        using var process = Process.Start(new ProcessStartInfo(ffmpeg, "-hide_banner -loglevel error -y " + arguments)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("ffmpeg failed: " + errors);
        }
    }
}
