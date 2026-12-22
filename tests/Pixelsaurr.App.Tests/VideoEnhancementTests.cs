using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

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
    public async Task The_drawing_follows_volume_fades_mute_and_effects()
    {
        var viewModel = await OpenClip();
        await viewModel.ImportAsync([_tone], addToTimeline: true);
        var (track, clip) = viewModel.Project.Tracks
            .Where(t => t.Kind == TrackKind.Audio)
            .SelectMany(t => t.Clips.Select(c => (t, c)))
            .First(p => viewModel.Project.FindMedia(p.c.MediaId)!.Path == _tone);
        await Eventually(() => viewModel.SoundOf(track, clip) is not null);
        var middle = clip.Start + new MediaTime(clip.Duration.Ticks / 2);
        float Height() => viewModel.SoundOf(track, clip)!.Heard(middle, middle + new MediaTime(MediaTime.TicksPerSecond)).High;
        var full = Height();

        viewModel.SetTrackVolume(track, 50);
        Assert.Equal(full / 2, Height(), 0.01f);
        Assert.Empty(viewModel.DistortionWarning);

        viewModel.SelectClip(clip.Id, additive: false);
        viewModel.ClipFadeInSeconds = 1;
        Assert.Equal(0, viewModel.SoundOf(track, viewModel.Project.FindClip(clip.Id)!.Value.Clip)!.Heard(clip.Start, clip.Start).High);

        viewModel.SetTrackMuted(track, true);
        Assert.True(viewModel.SoundOf(track, clip)!.IsSilenced);
        viewModel.SetTrackMuted(track, false);
        viewModel.SetTrackVolume(track, 100);
        viewModel.ClipFadeInSeconds = 0;
        clip = viewModel.Project.FindClip(clip.Id)!.Value.Clip;


        viewModel.ShowEnhancementCommand.Execute(null);
        viewModel.Normalizes = true;
        await viewModel.ProfilesReady;
        await Eventually(() => viewModel.SoundOf(track, clip) is not null && Height() != full);
        await viewModel.ImprovedWaveformsReady;
        var improved = Height();

        viewModel.TargetDecibels = -24;
        _ = Height();
        await viewModel.ImprovedWaveformsReady;
        Assert.NotEqual(improved, Height());

        viewModel.HearOriginal = true;
        var sound = viewModel.SoundOf(track, clip)!;
        Assert.True(sound.Compares);
        Assert.Equal(full, Height(), 0.01f);
        Assert.NotEqual(full, sound.Improved(middle, middle + new MediaTime(MediaTime.TicksPerSecond)).High);
        Assert.NotEmpty(viewModel.EnhanceStatus);
    }

    [Fact]
    public async Task Effects_that_would_change_nothing_say_why()
    {
        var viewModel = await OpenClip();
        await viewModel.ImportAsync([_tone], addToTimeline: true);
        viewModel.ShowEnhancementCommand.Execute(null);
        viewModel.ReducesNoise = true;
        viewModel.Equalizes = true;
        viewModel.Compresses = true;
        viewModel.CompressionPercent = 0;
        await viewModel.ProfilesReady;

        // A steady tone has no quiet moment to learn the noise from.
        Assert.NotEmpty(viewModel.NoiseNote);
        Assert.NotEmpty(viewModel.ToneNote);
        Assert.NotEmpty(viewModel.CompressionNote);
        Assert.Empty(viewModel.LoudnessNote);
        viewModel.Bass = 4;
        Assert.Empty(viewModel.ToneNote);
        Assert.Contains("+4", viewModel.BassText, StringComparison.Ordinal);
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
