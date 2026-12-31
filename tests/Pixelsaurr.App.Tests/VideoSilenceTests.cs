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

    [Fact]
    public async Task Summary_saves_a_copy_without_pauses_next_to_the_project_and_never_overwrites()
    {
        var viewModel = NewProject();
        var spoken = Path.Combine(_root, "spoken.mp4");
        Ffmpeg("-f lavfi -i testsrc=size=320x240:rate=30:duration=6 -i \"" + Voice() + "\" -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest \"" + spoken + "\"");
        await viewModel.ImportAsync([spoken], addToTimeline: true);
        viewModel.SeekTo(MediaTime.FromSeconds(3));
        viewModel.AddTitleCommand.Execute(null);
        var path = Path.Combine(_root, "talk.pixelsaurr");
        _dialogs.SavePaths.Enqueue(path);

        await _main.CreateSummaryAsync(viewModel);
        var first = Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
        var original = File.ReadAllBytes(path);
        await _main.CreateSummaryAsync(viewModel);

        Assert.True(File.Exists(Path.Combine(_root, "talk - summary.pixelsaurr")));
        Assert.True(File.Exists(Path.Combine(_root, "talk - summary 2.pixelsaurr")));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.NotSame(viewModel, first);
        Assert.InRange(first.Project.Duration.TotalSeconds, 4, 8);
        Assert.True(viewModel.Project.Duration > first.Project.Duration);
        Assert.Single(viewModel.Project.Tracks[0].Clips);

        var pieces = first.Project.Tracks[0].Clips;
        Assert.Equal(3, pieces.Length);
        Assert.All(pieces.Skip(1), c => Assert.Equal(TransitionKind.CrossDissolve, c.TransitionIn?.Kind));
        // The title was at second 3 of the original, in the middle of the second spoken stretch.
        var title = Assert.Single(first.Project.Tracks.SelectMany(t => t.Clips), c => c.Title is not null);
        var moment = pieces.First(c => title.Start >= c.Start && title.Start < c.End);
        Assert.InRange(moment.ToSourceTime(title.Start).TotalSeconds, 2.95, 3.05);
    }
}
