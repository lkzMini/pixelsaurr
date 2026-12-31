using Whisper.net;

namespace Pixelsaurr.Media.Speech;

/// <summary>Something said, with when it is said in seconds.</summary>
public sealed record SpokenLine(double Start, double End, string Text);

public interface ISpeechToText
{
    bool HasModel(SpeechModel model);

    Task DownloadAsync(SpeechModel model, IProgress<double>? progress, CancellationToken cancellationToken);

    /// <param name="samples">Mono sound at <see cref="SpeechAudio.SampleRate"/>.</param>
    /// <param name="language">"es" or "en".</param>
    /// <param name="progress">From 0 to 1.</param>
    Task<IReadOnlyList<SpokenLine>> TranscribeAsync(
        SpeechModel model, float[] samples, string language, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>Speech to text with whisper.cpp, on this computer: nothing is sent anywhere.</summary>
public sealed class WhisperSpeechToText(Func<string> modelsDirectory) : ISpeechToText
{
    /// <summary>Loads the library, which says what it can use of this computer. Throws when it does not load.</summary>
    public static string LoadLibrary() => WhisperFactory.GetRuntimeInfo() ?? throw new DllNotFoundException("whisper");

    public bool HasModel(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.IsIn(modelsDirectory());
    }

    public Task DownloadAsync(SpeechModel model, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.DownloadAsync(modelsDirectory(), progress, cancellationToken);
    }

    /// <summary>Longest text of a line, so that it fits on two rows.</summary>
    public const int LineLength = 80;

    public async Task<IReadOnlyList<SpokenLine>> TranscribeAsync(
        SpeechModel model, float[] samples, string language, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        // Loading the model and the work itself take long: away from the caller's thread.
        return await Task.Run(
            async () =>
            {
                var lines = new List<SpokenLine>();
                using var factory = WhisperFactory.FromPath(Path.Combine(modelsDirectory(), model.FileName));
                var builder = factory.CreateBuilder()
                    .WithLanguage(language)
                    .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 2, 8))
                    .WithProgressHandler(percent => progress?.Report(percent / 100.0))
                    .WithTokenTimestamps()
                    .SplitOnWord()
                    .WithMaxSegmentLength(LineLength);
                var processor = builder.Build();
                await using (processor.ConfigureAwait(false))
                {
                    await foreach (var segment in processor.ProcessAsync(samples, cancellationToken).ConfigureAwait(false))
                    {
                        lines.Add(new SpokenLine(segment.Start.TotalSeconds, segment.End.TotalSeconds, segment.Text.Trim()));
                    }
                }

                return (IReadOnlyList<SpokenLine>)lines;
            },
            cancellationToken).ConfigureAwait(false);
    }
}
