using System.Security.Cryptography;
using System.Text;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Media.Audio;

/// <summary>
/// Builds the <see cref="Waveform"/> of an audio file off the UI thread and caches it under the cache folder. The cache
/// key includes the file path, size, last write time and bucket count, so changing or relinking the file invalidates it.
/// </summary>
public sealed class WaveformBuilder(IMediaBackend backend, string cacheDirectory)
{
    private const string Magic = "LZW1";
    private readonly string _directory = Path.Combine(cacheDirectory, "waveforms");

    public Task<Waveform?> BuildAsync(string path, MediaTime duration, CancellationToken cancellationToken = default) =>
        Task.Run(() => Build(path, duration, cancellationToken), cancellationToken);

    /// <returns>The waveform, or null when the file is missing or has no decodable audio.</returns>
    public Waveform? Build(string path, MediaTime duration, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists || duration.Ticks <= 0)
        {
            return null;
        }

        var bucketCount = Waveform.BucketCountFor(duration);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{bucketCount}")))[..32];
        var file = Path.Combine(_directory, key + ".wave");
        if (File.Exists(file) && TryRead(file, duration, bucketCount, out var cached))
        {
            return cached;
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var decoder = backend.OpenAudio(path);
            var min = new float[bucketCount];
            var max = new float[bucketCount];
            Array.Fill(min, float.PositiveInfinity);
            Array.Fill(max, float.NegativeInfinity);
            var expectedFrames = Math.Max(1, duration.ToRational(1, AudioFormat.SampleRate));
            long frame = 0;
            while (decoder.ReadNext(cancellationToken) is { } block)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (block.FrameCount == 0)
                {
                    continue;
                }

                var samples = block.Samples;
                var channels = block.Channels;
                for (var i = 0; i < block.FrameCount; i++)
                {
                    var low = float.PositiveInfinity;
                    var high = float.NegativeInfinity;
                    var offset = i * channels;
                    for (var channel = 0; channel < channels; channel++)
                    {
                        var sample = samples[offset + channel];
                        if (sample < low)
                        {
                            low = sample;
                        }

                        if (sample > high)
                        {
                            high = sample;
                        }
                    }

                    var bucket = (int)Math.Min(bucketCount - 1, (long)((Int128)frame * bucketCount / expectedFrames));
                    if (low < min[bucket])
                    {
                        min[bucket] = low;
                    }

                    if (high > max[bucket])
                    {
                        max[bucket] = high;
                    }

                    frame++;
                }
            }

            if (frame == 0)
            {
                return null;
            }

            for (var i = 0; i < bucketCount; i++)
            {
                if (float.IsPositiveInfinity(min[i]))
                {
                    min[i] = 0;
                    max[i] = 0;
                }
            }

            Directory.CreateDirectory(_directory);
            CacheFile.TryWrite(file, stream => Write(stream, duration, min, max));
            return new Waveform(file, duration, bucketCount, min, max);
        }
        catch (MediaException)
        {
            return null;
        }
    }

    private static void Write(Stream stream, MediaTime duration, float[] min, float[] max)
    {
        using var writer = new BinaryWriter(stream);
        writer.Write(Encoding.ASCII.GetBytes(Magic));
        writer.Write(duration.Ticks);
        writer.Write(min.Length);
        for (var i = 0; i < min.Length; i++)
        {
            writer.Write(min[i]);
            writer.Write(max[i]);
        }
    }

    private static bool TryRead(string file, MediaTime duration, int bucketCount, out Waveform waveform)
    {
        waveform = null!;
        try
        {
            using var stream = File.OpenRead(file);
            if (stream.Length != 4 + 8 + 4 + bucketCount * 8L)
            {
                return false;
            }

            using var reader = new BinaryReader(stream);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != Magic || reader.ReadInt64() != duration.Ticks || reader.ReadInt32() != bucketCount)
            {
                return false;
            }

            var min = new float[bucketCount];
            var max = new float[bucketCount];
            for (var i = 0; i < bucketCount; i++)
            {
                min[i] = reader.ReadSingle();
                max[i] = reader.ReadSingle();
            }

            waveform = new Waveform(file, duration, bucketCount, min, max);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
