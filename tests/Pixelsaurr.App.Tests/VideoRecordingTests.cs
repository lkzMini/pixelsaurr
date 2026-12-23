using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.Tests;

public sealed partial class VideoDocumentViewModelTests
{
    private const int Second = 48000;

    private string ProjectPath => Path.Combine(_root, "demo.pixelsaurr");

    private VideoDocumentViewModel NewProject()
    {
        _services.Settings.RecordCountdownSeconds = 0;
        _dialogs.NewDocument = VideoDocument.CreateBlank("demo", new VideoSettings(320, 240, FrameRate.Fps25), "Video 1", "Audio 1");
        _main.NewVideoCommand.Execute(null);
        _dialogs.SavePath = ProjectPath;
        return Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
    }

    private static async Task Arm(VideoDocumentViewModel viewModel)
    {
        AudioHeader(viewModel).IsArmed = true;
        await viewModel.MicrophoneReady;
    }

    private async Task Record(VideoDocumentViewModel viewModel, int frames)
    {
        await viewModel.ToggleRecordingCommand.ExecuteAsync(null);
        Assert.Equal(RecordingState.Recording, viewModel.RecordingState);
        _audio.Microphone.Capture(frames);
    }

    private static async Task Eventually(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 20_000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "timed out");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task A_take_of_a_saved_project_is_one_undoable_clip_next_to_it()
    {
        var viewModel = NewProject();
        await Arm(viewModel);

        Assert.True(await _main.SaveDocumentAsync(viewModel, saveAs: false));
        await Record(viewModel, Second);
        viewModel.StopRecording();

        var wav = Path.Combine(_root, "demo - voice 001.wav");
        Assert.True(File.Exists(wav));
        var media = Assert.Single(viewModel.Project.Media);
        Assert.Equal(wav, media.Path);
        var clip = Assert.Single(viewModel.Project.Tracks[1].Clips);
        Assert.Equal((MediaTime.Zero, MediaTime.FromSeconds(1)), (clip.Start, clip.Duration));
        Assert.Equal(RecordingState.Idle, viewModel.RecordingState);
        Assert.False(viewModel.IsPlaying);
        Assert.True(viewModel.IsArmed);

        viewModel.Document.History.Undo();
        Assert.Empty(viewModel.Project.Media);
        Assert.Empty(viewModel.Project.Tracks[1].Clips);
        Assert.Empty(viewModel.Library);
        Assert.True(File.Exists(wav));
        viewModel.Document.History.Redo();
        Assert.Single(viewModel.Project.Tracks[1].Clips);
    }

    [Fact]
    public async Task One_click_records_on_a_voice_track_created_once_and_never_asks_to_save()
    {
        var viewModel = NewProject();
        _dialogs.SavePath = null;

        await Record(viewModel, Second);
        viewModel.StopRecording();
        viewModel.SeekTo(MediaTime.Zero);
        await viewModel.MicrophoneReady;
        await Record(viewModel, Second);
        viewModel.StopRecording();

        Assert.Equal(3, viewModel.Project.Tracks.Count);
        Assert.Equal(viewModel.Project.Tracks[2].Id, viewModel.Project.VoiceTrackId);
        Assert.Empty(viewModel.Project.Tracks[1].Clips);
        Assert.Null(viewModel.Document.FilePath);
        Assert.Empty(_dialogs.Messages);
        Assert.All(viewModel.Project.Media, m => Assert.StartsWith(_services.Paths.RecordingsDirectory, m.Path, StringComparison.OrdinalIgnoreCase));
        Assert.All(viewModel.Project.Media, m => Assert.True(m.Exists));
    }

    [Fact]
    public async Task A_new_take_replaces_only_the_stretch_it_overlaps()
    {
        var viewModel = NewProject();
        await Record(viewModel, 3 * Second);
        viewModel.StopRecording();
        var track = viewModel.Project.Tracks[2];
        var first = Assert.Single(track.Clips);
        var files = viewModel.Project.Media.Select(m => m.Path).ToList();

        viewModel.SeekTo(MediaTime.FromSeconds(1));
        await viewModel.MicrophoneReady;
        // Over existing audio the take is aligned with the playback clock, so what arrives before it moves is dropped.
        await viewModel.ToggleRecordingCommand.ExecuteAsync(null);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        _audio.Microphone.Capture(Second);
        viewModel.StopRecording();

        // The take lasts what arrived, a frame more or less than a second.
        Assert.Equal(3, track.Clips.Length);
        var (before, take, after) = (track.Clips[0], track.Clips[1], track.Clips[2]);
        Assert.Equal((MediaTime.Zero, MediaTime.FromSeconds(1)), (before.Start, before.Duration));
        Assert.Equal((MediaTime.FromSeconds(1), MediaTime.Zero), (take.Start, take.SourceIn));
        Assert.InRange(take.Duration.TotalSeconds, 0.9, 1.2);
        Assert.Equal((take.End, take.End, MediaTime.FromSeconds(3)), (after.Start, after.SourceIn, after.End));
        Assert.All(files, f => Assert.True(File.Exists(f)));
        viewModel.Document.History.Undo();
        Assert.Equal(first, Assert.Single(track.Clips));
        viewModel.Document.History.Redo();
        Assert.Equal(3, track.Clips.Length);
    }

    [Fact]
    public async Task Saving_moves_the_takes_next_to_the_project_including_undone_ones()
    {
        var viewModel = NewProject();
        await Record(viewModel, Second);
        viewModel.StopRecording();
        await viewModel.MicrophoneReady;
        await Record(viewModel, Second);
        viewModel.StopRecording();
        var originals = viewModel.Project.Media.Select(m => m.Path).ToList();
        viewModel.Document.History.Undo();

        Assert.True(await _main.SaveDocumentAsync(viewModel, saveAs: false));
        viewModel.Document.History.Redo();

        Assert.Equal(
            [Path.Combine(_root, "demo - voice 001.wav"), Path.Combine(_root, "demo - voice 002.wav")],
            viewModel.Project.Media.Select(m => m.Path));
        Assert.All(viewModel.Project.Media, m => Assert.True(m.Exists));
        Assert.All(originals, f => Assert.False(File.Exists(f)));
        var saved = Assert.IsType<VideoDocument>(_services.Serializer.Load(ProjectPath, Path.Combine(_root, "extracted")));
        Assert.Equal(viewModel.Project.VoiceTrackId, saved.VoiceTrackId);
    }

    [Fact]
    public async Task A_save_that_fails_leaves_the_takes_where_they_were()
    {
        var viewModel = NewProject();
        await Record(viewModel, Second);
        viewModel.StopRecording();
        var original = Assert.Single(viewModel.Project.Media).Path;
        Directory.CreateDirectory(ProjectPath);

        Assert.False(await _main.SaveDocumentAsync(viewModel, saveAs: false));

        Assert.Equal(original, Assert.Single(viewModel.Project.Media).Path);
        Assert.True(File.Exists(original));
        Assert.False(File.Exists(Path.Combine(_root, "demo - voice 001.wav")));
    }

    [Fact]
    public async Task A_track_armed_by_hand_becomes_the_voice_track()
    {
        var viewModel = NewProject();
        await Arm(viewModel);

        await Record(viewModel, Second);
        viewModel.StopRecording();

        Assert.Equal(2, viewModel.Project.Tracks.Count);
        Assert.Equal(viewModel.Project.Tracks[1].Id, viewModel.Project.VoiceTrackId);
    }

    [Fact]
    public async Task Without_a_microphone_the_track_is_disarmed_with_a_message()
    {
        var viewModel = NewProject();
        _audio.HasMicrophone = false;

        await Arm(viewModel);

        Assert.False(viewModel.IsArmed);
        Assert.False(AudioHeader(viewModel).IsArmed);
        Assert.Contains("microphone", Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unplugging_the_microphone_keeps_the_take()
    {
        var viewModel = NewProject();
        await Arm(viewModel);
        await Record(viewModel, Second);
        var microphone = _audio.Microphone;
        await Eventually(() => microphone.AvailableFrames == 0);

        microphone.Connected = false;
        await Eventually(() => _dialogs.Messages.Count == 1);

        Assert.Equal(RecordingState.Idle, viewModel.RecordingState);
        Assert.False(viewModel.IsArmed);
        Assert.True(microphone.Disposed);
        Assert.Single(viewModel.Project.Tracks[1].Clips);
    }

    [Fact]
    public async Task Closing_the_tab_while_recording_keeps_the_take_and_asks_to_save()
    {
        var viewModel = NewProject();
        await Arm(viewModel);
        await Record(viewModel, Second);
        _dialogs.SaveChoices.Enqueue(Services.SaveChangesChoice.Save);

        await _main.CloseTabCommand.ExecuteAsync(null);

        Assert.DoesNotContain(viewModel, _main.Tabs);

        // Stopping the take opens the microphone again to show its level: the one that is on its way is let go when it comes.
        await viewModel.MicrophoneReady;
        Assert.True(_audio.Microphone.Disposed);
        var saved = _services.Serializer.Load(ProjectPath, Path.Combine(_root, "extracted"));
        Assert.Single(Assert.IsType<VideoDocument>(saved).Tracks[1].Clips);
    }

    [Fact]
    public async Task While_recording_the_transport_only_stops_and_other_tracks_can_be_muted()
    {
        var viewModel = NewProject();
        viewModel.AddAudioTrackCommand.Execute(null);
        viewModel.MuteOtherTracks = true;
        viewModel.TrackHeaders.Last().IsArmed = true;
        await viewModel.MicrophoneReady;
        await Record(viewModel, Second);

        Assert.Equal([false, true], viewModel.AudioTimeline.Tracks.Select(t => t.IsAudible));
        viewModel.StepForwardCommand.Execute(null);
        viewModel.PlayForwardCommand.Execute(null);
        Assert.Equal(RecordingState.Recording, viewModel.RecordingState);

        viewModel.TogglePlayCommand.Execute(null);

        Assert.Equal(RecordingState.Idle, viewModel.RecordingState);
        Assert.Equal([true, true], viewModel.AudioTimeline.Tracks.Select(t => t.IsAudible));
    }

    [Fact]
    public async Task The_countdown_can_be_cancelled_without_creating_files()
    {
        var viewModel = NewProject();
        _services.Settings.RecordCountdownSeconds = 5;
        await Arm(viewModel);

        var recording = viewModel.ToggleRecordingCommand.ExecuteAsync(null);
        await Eventually(() => viewModel.RecordStatus.Contains('5'));
        Assert.Equal(RecordingState.Countdown, viewModel.RecordingState);
        await viewModel.ToggleRecordingCommand.ExecuteAsync(null);
        await recording;

        Assert.Equal(RecordingState.Idle, viewModel.RecordingState);
        Assert.Empty(Directory.EnumerateFiles(_root, "demo - voice*"));
        Assert.Empty(viewModel.Project.Media);
    }

    [Fact]
    public async Task The_chosen_microphone_is_used_and_remembered()
    {
        var viewModel = NewProject();
        await Arm(viewModel);
        await Eventually(() => viewModel.InputDevices.Count == 2);

        viewModel.SelectedInputDevice = viewModel.InputDevices[1];
        await viewModel.MicrophoneReady;

        Assert.Equal("Fake microphone", _audio.Microphone.Name);
        Assert.True(_audio.Opened[0].Disposed);
        Assert.Equal("Fake microphone", _services.Settings.AudioInputDevice);
    }
}
