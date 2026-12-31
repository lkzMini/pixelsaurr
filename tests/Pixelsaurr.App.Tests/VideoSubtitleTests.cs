using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Speech;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    private sealed class FakeSpeech : ISpeechToText
    {
        public List<SpeechModel> Downloaded { get; } = [];

        public string? Language { get; private set; }

        public float Loudest { get; private set; }

        public bool HasModel(SpeechModel model) => Downloaded.Contains(model);

        public Task DownloadAsync(SpeechModel model, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            Downloaded.Add(model);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<SpokenLine>> TranscribeAsync(
            SpeechModel model, float[] samples, string language, IProgress<double>? progress, CancellationToken cancellationToken)
        {
            Language = language;
            Loudest = samples.Max();
            return Task.FromResult<IReadOnlyList<SpokenLine>>(
            [
                new(0, 1.8, "hello there"),
                new(1.2, 2.2, "nobody says this in the pause"),
                new(2.4, 4, "a second line that is quite long and has to be shown on two rows"),
                new(5.5, 6, "[Music]"),
            ]);
        }
    }

    [Fact]
    public async Task Subtitles_are_downloaded_once_written_on_their_own_row_and_corrected_by_hand()
    {
        var speech = new FakeSpeech();
        _services.Media.Speech = speech;
        var viewModel = await WithVoice();
        viewModel.SubtitleLanguageIndex = 0;

        _dialogs.Confirms = false;
        await viewModel.GenerateSubtitlesCommand.ExecuteAsync(null);
        Assert.Empty(speech.Downloaded);
        Assert.False(viewModel.HasSubtitles);
        Assert.Contains("148 MB", Assert.Single(_dialogs.Confirmations), StringComparison.Ordinal);

        _dialogs.Confirms = true;
        await viewModel.GenerateSubtitlesCommand.ExecuteAsync(null);

        Assert.Equal("es", speech.Language);
        Assert.InRange(speech.Loudest, 0.05f, 1f);
        var track = Assert.Single(viewModel.Project.Tracks, t => t.IsSubtitles);
        Assert.Equal(2, track.Clips.Length);
        Assert.InRange(track.Clips[0].End.TotalSeconds, 0.9, 1.3);
        Assert.Equal("hello there", viewModel.SubtitleRows[0].Text);
        Assert.Contains('\n', viewModel.SubtitleRows[1].Text);

        var row = viewModel.SubtitleRows[0];
        row.Text = "Hello, there";
        Assert.Same(row, viewModel.SubtitleRows[0]);
        Assert.Equal("Hello, there", track.Clips[0].Title!.Text);

        viewModel.AddTitleCommand.Execute(null);
        Assert.Equal(2, track.Clips.Length);

        viewModel.SubtitleRows[1].RemoveCommand.Execute(null);
        Assert.Single(viewModel.SubtitleRows);
        viewModel.Document.History.Undo();
        Assert.Equal(2, viewModel.SubtitleRows.Count);

        await viewModel.GenerateSubtitlesCommand.ExecuteAsync(null);
        Assert.Single(speech.Downloaded);
        Assert.Equal(2, track.Clips.Length);
        Assert.Single(viewModel.Project.Tracks, t => t.IsSubtitles);
    }
}
