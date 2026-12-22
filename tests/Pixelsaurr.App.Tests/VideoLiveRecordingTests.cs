using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    [Fact]
    public async Task The_take_shows_as_a_clip_from_the_start_and_grows_with_its_waveform()
    {
        var viewModel = NewProject();

        await Record(viewModel, Second);
        await Eventually(() =>
        {
            viewModel.Tick();
            // The recorder may deliver the samples between reading the level and reading the waveform of one tick.
            return viewModel.LiveTake is { Peaks.Count: >= 40 } && viewModel.InputLevel > 0;
        });

        var take = viewModel.LiveTake!;
        Assert.True(take.IsRecording);
        Assert.Equal(viewModel.ArmedTrack, take.Track);
        Assert.Equal(MediaTime.FromSeconds(1), take.Duration);
        Assert.InRange(take.Peaks[^1].Max, 0.2f, 0.3f);
        Assert.True(viewModel.IsMicrophoneOn);
        Assert.Equal(MicrophoneLevel.Good, viewModel.Level);

        viewModel.StopRecording();
        Assert.Null(viewModel.LiveTake);
    }

    [Fact]
    public async Task The_microphone_can_be_checked_and_its_volume_changed_without_a_voice_track()
    {
        var viewModel = NewProject();

        viewModel.IsMicrophoneOn = true;
        await viewModel.MicrophoneReady;
        viewModel.InputVolumePercent = 200;
        _audio.Microphone.Capture(Second / 10);
        await Eventually(() =>
        {
            viewModel.Tick();
            return viewModel.InputLevel > 0;
        });

        Assert.Equal(2, viewModel.Project.Tracks.Count);
        Assert.Equal(200, _services.Settings.RecordInputGainPercent);
        Assert.Equal(MicrophoneLevel.Good, viewModel.Level);

        viewModel.IsMicrophoneOn = false;
        Assert.True(_audio.Microphone.Disposed);
        Assert.False(viewModel.IsMicrophoneOn);
    }
}
