using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Speech;

/// <summary>What the speech model is given, and what is made of what it hears.</summary>
public static class SpeechAudio
{
    public const int SampleRate = 16000;

    private const int Ratio = AudioFormat.SampleRate / SampleRate;
    private const int Block = SampleRate;
    private const int RowLength = 42;

    /// <summary>The sound of the timeline as mono at 16 kHz.</summary>
    public static float[] Render(AudioTimeline timeline, MediaTime duration, Func<string, IAudioDecoder> open, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var samples = new float[(int)Math.Ceiling(duration.TotalSeconds * SampleRate)];
        using var mixer = new AudioMixer(timeline, open);
        var block = new float[Block * Ratio * AudioFormat.Channels];
        for (var start = 0; start < samples.Length; start += Block)
        {
            mixer.MixInto((long)start * Ratio, Block * Ratio, block, cancellationToken);
            var count = Math.Min(Block, samples.Length - start);
            for (var i = 0; i < count; i++)
            {
                var sum = 0f;
                for (var j = 0; j < Ratio * AudioFormat.Channels; j++)
                {
                    sum += block[i * Ratio * AudioFormat.Channels + j];
                }

                samples[start + i] = Math.Clamp(sum / (Ratio * AudioFormat.Channels), -1, 1);
            }
        }

        return samples;
    }

    /// <summary>
    /// The lines that can be shown: without notes such as "[Music]", without what was "heard" where nobody speaks (the
    /// model invents words over silence), one after another and on two rows at most.
    /// </summary>
    public static IReadOnlyList<SpokenLine> Tidy(IReadOnlyList<SpokenLine> lines, IReadOnlyList<(double Start, double End)> speech, double duration)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(speech);
        var tidy = new List<SpokenLine>();
        foreach (var line in lines.OrderBy(l => l.Start))
        {
            var text = line.Text.Trim();
            if (text.Length == 0 || (text[0] is '[' or '(' or '*' or '♪'))
            {
                continue;
            }

            var heard = speech.Where(s => s.Start < line.End && line.Start < s.End).ToList();
            if (heard.Count == 0)
            {
                continue;
            }

            // The times of the model run into the silences around the words; the measured voice does not.
            var start = Math.Max(Math.Clamp(Math.Max(line.Start, heard[0].Start), 0, duration), tidy.Count > 0 ? tidy[^1].End : 0);
            var end = Math.Clamp(Math.Min(line.End, heard[^1].End), 0, duration);
            if (end - start >= 0.1)
            {
                tidy.Add(new SpokenLine(start, end, Wrap(text)));
            }
        }

        return tidy;
    }

    /// <summary>Breaks a long line in two rows of similar length.</summary>
    public static string Wrap(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= RowLength)
        {
            return text;
        }

        var best = -1;
        for (var i = text.IndexOf(' '); i >= 0; i = text.IndexOf(' ', i + 1))
        {
            if (best < 0 || Math.Abs(i - text.Length / 2) < Math.Abs(best - text.Length / 2))
            {
                best = i;
            }
        }

        return best < 0 ? text : $"{text[..best]}\n{text[(best + 1)..]}";
    }
}
