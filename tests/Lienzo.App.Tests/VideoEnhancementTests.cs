using Lienzo.App.ViewModels;
using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;

namespace Lienzo.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    [Fact]
    public async Task Improve_voice_applies_to_the_track_of_the_take_and_can_be_compared_and_undone()
    {
        var viewModel = NewProject();
        await Record(viewModel, Second);
        viewModel.StopRecording();
        var track = viewModel.Project.Tracks[2];

        viewModel.ShowEnhancementCommand.Execute(null);
        Assert.True(viewModel.ShowsEnhancement);
        viewModel.ImproveVoiceCommand.Execute(null);
        await viewModel.ProfilesReady;
        await Eventually(() => viewModel.AudioTimeline.Tracks[1].Clips[0].Processing is not null);

        Assert.Equal(AudioEnhancement.Voice, track.Enhancement);
        Assert.Equal("Clearer voice", viewModel.SelectedTonePreset!.Label);

        viewModel.HearOriginal = true;
        Assert.Null(viewModel.AudioTimeline.Tracks[1].Clips[0].Processing);
        viewModel.HearOriginal = false;

        viewModel.Bass = 2;
        viewModel.Bass = 5;
        Assert.Null(viewModel.SelectedTonePreset);
        viewModel.ReducesNoise = false;

        viewModel.Document.History.Undo();
        Assert.True(track.Enhancement.ReducesNoise);
        viewModel.Document.History.Undo();
        Assert.Equal(AudioEnhancement.Voice, track.Enhancement);
        viewModel.Document.History.Undo();
        Assert.Equal(AudioEnhancement.Off, track.Enhancement);
        Assert.Null(viewModel.AudioTimeline.Tracks[1].Clips[0].Processing);
    }

    [Fact]
    public void Asking_to_improve_with_no_sound_says_what_to_do()
    {
        var viewModel = NewProject();

        viewModel.ShowEnhancementCommand.Execute(null);

        Assert.False(viewModel.ShowsEnhancement);
        Assert.NotEmpty(viewModel.TimelineNotice);
    }
}
