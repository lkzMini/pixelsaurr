using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    /// <summary>A tone that stands for a voice, silent from 1 to 2.5 s and from 4 to 5 s.</summary>
    private string Voice()
    {
        var path = Path.Combine(_root, "voice.wav");
        Ffmpeg("-f lavfi -i sine=frequency=440:duration=6 -af \"volume='if(between(t,1,2.5)+between(t,4,5),0,1)':eval=frame\" -ar 48000 \"" + path + "\"");
        return path;
    }

    private async Task<VideoDocumentViewModel> WithVoice()
    {
        var viewModel = NewProject();
        await viewModel.ImportAsync([Voice()], addToTimeline: true);
        return viewModel;
    }

    private static async Task Listened(VideoDocumentViewModel viewModel)
    {
        await viewModel.EnvelopesReady.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Cut_silences_shows_what_it_will_cut_and_is_undone_in_one_step()
    {
        var viewModel = await WithVoice();

        viewModel.ShowsSilences = true;
        await Listened(viewModel);

        Assert.Equal(2, viewModel.SilencePreview.Count);
        Assert.InRange(viewModel.SilencePreview[0].Start.TotalSeconds, 1.05, 1.25);
        Assert.InRange(viewModel.SilencePreview[0].End.TotalSeconds, 2.25, 2.45);
        var removed = viewModel.SilencePreview.Sum(p => p.Length.TotalSeconds);

        viewModel.SilenceMinimumSeconds = 1.2m;
        Assert.Single(viewModel.SilencePreview);
        viewModel.SilenceMinimumSeconds = 0.6m;

        viewModel.CutSilencesCommand.Execute(null);

        Assert.InRange(viewModel.Project.Duration.TotalSeconds, 6 - removed - 0.1, 6 - removed + 0.1);
        Assert.Equal(3, viewModel.Project.Tracks[1].Clips.Length);
        Assert.False(viewModel.ShowsSilences);
        Assert.Empty(viewModel.SilencePreview);

        viewModel.Document.History.Undo();
        Assert.Equal(MediaTime.FromSeconds(6), viewModel.Project.Duration);
        Assert.Single(viewModel.Project.Tracks[1].Clips);
    }
}
