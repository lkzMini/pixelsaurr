using System.Diagnostics;
using Lienzo.App.Services;
using Lienzo.App.ViewModels;
using Lienzo.Core;
using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;
using Lienzo.Imaging;
using Lienzo.Media.FFmpeg;

namespace Lienzo.App.Tests;

public sealed partial class VideoDocumentViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lienzo-video-tests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeAudio _audio = new();
    private readonly AppServices _services;
    private readonly MainWindowViewModel _main;
    private readonly string _clip;
    private readonly string _tone;
    private readonly string _photo;

    public VideoDocumentViewModelTests()
    {
        Localizer.Instance.SetLanguage("en");
        Directory.CreateDirectory(_root);
        var env = new Dictionary<string, string> { ["HOME"] = _root };
        _services = new AppServices(new AppPaths(k => env.GetValueOrDefault(k), isWindows: false), new SkiaRasterCodec(), _audio.Platform);
        _main = new MainWindowViewModel(_services, _dialogs);
        _clip = Path.Combine(_root, "clip.mp4");
        _tone = Path.Combine(_root, "tone.wav");
        _photo = Path.Combine(_root, "photo.png");
        Ffmpeg("-f lavfi -i testsrc=size=320x240:rate=25:duration=2 -f lavfi -i sine=frequency=440:duration=2 -c:v libx264 -pix_fmt yuv420p -g 10 -c:a aac -shortest \"" + _clip + "\"");
        Ffmpeg("-f lavfi -i sine=frequency=440:duration=1 -ar 48000 \"" + _tone + "\"");
        ImageExporter.Export(new PixelBuffer(64, 48), null, _photo, new ExportOptions(ExportFormat.Png));
    }

    public void Dispose()
    {
        foreach (var document in _main.Tabs.OfType<DocumentViewModel>())
        {
            document.Close();
        }

        _services.Dispose();
        RetryWhileInUse(() => Directory.Delete(_root, recursive: true));
    }

    /// <summary>Windows cannot move or delete a file a background thumbnail or waveform task is still reading, so it waits for them.</summary>
    private static void RetryWhileInUse(Action action)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (true)
        {
            try
            {
                action();
                return;
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(20);
            }
        }
    }

    private static void Ffmpeg(string arguments)
    {
        var path = FFmpegExecutable.Detect() ?? throw new InvalidOperationException("ffmpeg not in PATH");
        using var process = Process.Start(new ProcessStartInfo(path, "-hide_banner -loglevel error -y " + arguments) { UseShellExecute = false, RedirectStandardError = true })!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, errors);
    }

    private async Task<VideoDocumentViewModel> OpenClip()
    {
        await _main.OpenPathAsync(_clip);
        return Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
    }

    private static void WaitUntil(Func<bool> condition)
    {
        var deadline = Environment.TickCount64 + 5000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, "timed out");
            Thread.Sleep(5);
        }
    }

    [Fact]
    public async Task Opening_a_video_file_creates_a_project_sized_like_the_clip_with_linked_clips()
    {
        var viewModel = await OpenClip();

        var project = viewModel.Project;
        Assert.Equal((320, 240, FrameRate.Fps25), (project.Settings.Width, project.Settings.Height, project.Settings.FrameRate));
        var media = Assert.Single(project.Media);
        Assert.Equal(MediaKind.Video, media.Kind);
        Assert.Equal("h264", media.Properties!.Video!.Codec);
        var video = Assert.Single(project.Tracks[0].Clips);
        var audio = Assert.Single(project.Tracks[1].Clips);
        Assert.Equal((audio.Id, video.Id), (video.LinkedClipId, audio.LinkedClipId));
        Assert.InRange(video.Duration.TotalSeconds, 1.9, 2.1);
        var item = Assert.Single(viewModel.Library);
        WaitUntil(() => item.ThumbnailPath is not null);
        Assert.True(File.Exists(item.ThumbnailPath));
        Assert.Contains("320×240", item.Details, StringComparison.Ordinal);
        Assert.Contains("H264", item.Details, StringComparison.Ordinal);
        Assert.True(viewModel.Document.IsDirty);
    }

    [Fact]
    public async Task Importing_audio_and_stills_places_them_on_the_right_tracks_and_bad_files_are_reported_together()
    {
        var viewModel = await OpenClip();
        var bad = Path.Combine(_root, "broken.mp4");
        await File.WriteAllTextAsync(bad, "not a video", TestContext.Current.CancellationToken);

        await viewModel.ImportAsync([_tone, _photo, bad], addToTimeline: true);

        Assert.Equal(3, viewModel.Project.Media.Count);
        Assert.Equal(2, viewModel.Project.Tracks[0].Clips.Length);
        Assert.Equal(MediaKind.Image, viewModel.Project.FindMedia(viewModel.Project.Tracks[0].Clips[1].MediaId)!.Kind);
        Assert.Equal(2, viewModel.Project.Tracks[1].Clips.Length);
        var message = Assert.Single(_dialogs.Messages);
        Assert.Contains("broken.mp4", message.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("tone.wav", message.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Importing_the_same_file_twice_reuses_the_library_entry()
    {
        var viewModel = await OpenClip();

        await viewModel.ImportAsync([_clip], addToTimeline: true);

        Assert.Single(viewModel.Project.Media);
        Assert.Equal(2, viewModel.Project.Tracks[0].Clips.Length);
        viewModel.Document.History.Undo();
        Assert.Single(viewModel.Project.Tracks[0].Clips);
    }

    [Fact]
    public async Task Import_command_uses_the_media_picker_and_leaves_the_timeline_alone()
    {
        var viewModel = await OpenClip();
        _dialogs.MediaToImport = [_tone];

        await viewModel.ImportCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Library.Count);
        Assert.Single(viewModel.Project.Tracks[1].Clips);
    }

    [Fact]
    public async Task Seeking_shows_that_exact_frame_and_stepping_moves_one_frame()
    {
        var viewModel = await OpenClip();
        var frames = FrameRate.Fps25;

        viewModel.SeekTo(frames.FrameToTime(20));
        WaitUntil(() => viewModel.LatestFrame is { Frame: not null } f && f.Time == frames.FrameToTime(20));
        viewModel.StepForwardCommand.Execute(null);
        viewModel.StepForwardCommand.Execute(null);
        viewModel.StepBackCommand.Execute(null);

        Assert.Equal(frames.FrameToTime(21), viewModel.Playhead);
        WaitUntil(() => viewModel.LatestFrame is { } f && f.Time == frames.FrameToTime(21));
        Assert.Equal(frames.FrameToTime(21), viewModel.LatestFrame!.Frame!.Timestamp);
        viewModel.GoToEndCommand.Execute(null);
        Assert.Equal(viewModel.Project.Duration - frames.FrameDuration, viewModel.Playhead);
        viewModel.GoToStartCommand.Execute(null);
        Assert.Equal(MediaTime.Zero, viewModel.Playhead);
    }

    [Fact]
    public async Task Play_pause_and_the_jkl_keys_change_speed_and_direction()
    {
        var viewModel = await OpenClip();

        viewModel.PlayForwardCommand.Execute(null);
        Assert.True(viewModel.IsPlaying);
        Assert.Equal(string.Empty, viewModel.SpeedText);
        viewModel.PlayForwardCommand.Execute(null);
        Assert.Equal("2×", viewModel.SpeedText);
        viewModel.PlayForwardCommand.Execute(null);
        viewModel.PlayForwardCommand.Execute(null);
        Assert.Equal("4×", viewModel.SpeedText);
        viewModel.PlayBackwardCommand.Execute(null);
        Assert.Equal("-1×", viewModel.SpeedText);
        viewModel.PauseCommand.Execute(null);
        Assert.False(viewModel.IsPlaying);
        viewModel.TogglePlayCommand.Execute(null);
        Assert.True(viewModel.IsPlaying);
        viewModel.TogglePlayCommand.Execute(null);
        Assert.False(viewModel.IsPlaying);
    }

    [Fact]
    public async Task Playing_to_the_end_stops_and_reports_no_dropped_frames_on_a_small_clip()
    {
        var viewModel = await OpenClip();
        viewModel.SeekTo(MediaTime.Zero);
        WaitUntil(() => viewModel.LatestFrame is not null);
        viewModel.ResetPlaybackStats();

        viewModel.TogglePlayCommand.Execute(null);
        WaitUntil(() =>
        {
            viewModel.Tick();
            return !viewModel.IsPlaying || viewModel.Stats.FramesShown >= 45;
        });
        viewModel.Tick();

        Assert.InRange(viewModel.Stats.FramesShown, 40, 51);
        Assert.True(viewModel.Stats.FramesDropped <= 3, $"shown {viewModel.Stats.FramesShown} dropped {viewModel.Stats.FramesDropped} worst {viewModel.Stats.WorstDecodeMilliseconds:0} avg {viewModel.Stats.AverageDecodeMilliseconds:0.0}");
        Assert.Contains("frames", viewModel.StatsText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_file_is_offered_for_relinking_and_the_new_path_is_undoable()
    {
        var viewModel = await OpenClip();
        var projectPath = Path.Combine(_root, "p.lienzo");
        _dialogs.SavePath = projectPath;
        await _main.SaveCommand.ExecuteAsync(null);
        var moved = Path.Combine(_root, "other", "clip.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        _main.CloseTabCommand.Execute(null);
        RetryWhileInUse(() => File.Move(_clip, moved));
        _dialogs.DialogAnswers[typeof(RelinkViewModel)] = vm =>
        {
            var relink = (RelinkViewModel)vm;
            var item = Assert.Single(relink.Items);
            Assert.Equal("clip.mp4", item.Name);
            item.NewPath = moved;
            RelinkResult? chosen = null;
            relink.CloseRequested += (_, result) => chosen = result;
            relink.AcceptCommand.Execute(null);
            return chosen;
        };

        await _main.OpenPathAsync(projectPath);

        var reopened = Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
        var media = Assert.Single(reopened.Project.Media);
        Assert.Equal(moved, media.Path);
        Assert.True(reopened.Document.IsDirty);
        reopened.Document.History.Undo();
        Assert.Equal(_clip, media.Path);
    }

    [Fact]
    public async Task Relink_dialog_searches_a_folder_by_file_name()
    {
        var media = new MediaReference(MediaKind.Video, Path.Combine(_root, "perdido", "clip.mp4"));
        var nested = Path.Combine(_root, "new", "sub");
        Directory.CreateDirectory(nested);
        File.Copy(_clip, Path.Combine(nested, "clip.mp4"));
        _dialogs.Folder = Path.Combine(_root, "new");
        var relink = new RelinkViewModel([media], _dialogs);

        await relink.SearchFolderCommand.ExecuteAsync(null);

        Assert.Equal(Path.Combine(nested, "clip.mp4"), Assert.Single(relink.Items).NewPath);
    }

    [Fact]
    public async Task The_timeline_survives_save_and_reopen()
    {
        var viewModel = await OpenClip();
        _dialogs.SavePath = Path.Combine(_root, "q.lienzo");
        await _main.SaveCommand.ExecuteAsync(null);
        var saved = viewModel.Project.Tracks.Select(t => t.Clips).ToList();
        _main.CloseTabCommand.Execute(null);

        await _main.OpenPathAsync(Path.Combine(_root, "q.lienzo"));

        var reopened = Assert.IsType<VideoDocumentViewModel>(_main.ActiveDocument);
        Assert.Equal(saved[0], reopened.Project.Tracks[0].Clips);
        Assert.Equal(saved[1], reopened.Project.Tracks[1].Clips);
        Assert.Equal(FrameRate.Fps25, reopened.Project.Settings.FrameRate);
        Assert.Empty(_dialogs.Messages);
    }

    [Fact]
    public async Task Changing_the_preview_resolution_is_remembered_in_settings()
    {
        var viewModel = await OpenClip();

        viewModel.ResolutionIndex = 2;

        Assert.Equal(4, _services.Settings.PreviewResolutionDivisor);
    }

    private static TrackHeaderViewModel AudioHeader(VideoDocumentViewModel viewModel) =>
        Assert.Single(viewModel.TrackHeaders, h => h.HasAudioControls);

    [Fact]
    public async Task Track_headers_follow_the_row_order_and_only_audio_tracks_have_controls()
    {
        var viewModel = await OpenClip();
        viewModel.AddVideoTrackCommand.Execute(null);

        Assert.Equal(["Video 2", "Video 1", "Audio 1"], viewModel.TrackHeaders.Select(h => h.Track.Name));
        Assert.Equal([false, false, true], viewModel.TrackHeaders.Select(h => h.HasAudioControls));
    }

    [Fact]
    public async Task Mute_and_solo_are_separate_undo_steps_and_reach_the_audio_clock()
    {
        var viewModel = await OpenClip();
        var header = AudioHeader(viewModel);
        var steps = viewModel.Document.History.UndoCount;

        header.IsMuted = true;
        Assert.False(viewModel.AudioTimeline.Tracks[0].IsAudible);
        header.IsMuted = false;
        header.IsSolo = true;

        Assert.Equal(steps + 3, viewModel.Document.History.UndoCount);
        Assert.True(viewModel.Project.Tracks[1].IsSolo);
        viewModel.Document.History.Undo();
        viewModel.Document.History.Undo();
        Assert.True(header.IsMuted);
        Assert.False(header.IsSolo);
        Assert.False(viewModel.AudioTimeline.Tracks[0].IsAudible);
        viewModel.Document.History.Redo();
        Assert.False(header.IsMuted);
        Assert.True(viewModel.AudioTimeline.Tracks[0].IsAudible);
    }

    [Fact]
    public async Task Dragging_the_track_volume_is_one_undo_step_and_reaches_the_audio_clock()
    {
        var viewModel = await OpenClip();
        var header = AudioHeader(viewModel);
        var steps = viewModel.Document.History.UndoCount;

        header.VolumePercent = 80;
        header.VolumePercent = 50;
        header.VolumePercent = 50;

        Assert.Equal(steps + 1, viewModel.Document.History.UndoCount);
        Assert.Equal(0.5, viewModel.AudioTimeline.Tracks[0].Volume);
        Assert.Equal("50 %", header.VolumeText);
        viewModel.Document.History.Undo();
        Assert.Equal(100, header.VolumePercent);
        Assert.Equal(1, viewModel.AudioTimeline.Tracks[0].Volume);
        viewModel.Document.History.Redo();
        Assert.Equal(50, header.VolumePercent);
    }

    [Fact]
    public async Task Selecting_a_video_clip_edits_the_volume_and_fades_of_its_linked_audio()
    {
        var viewModel = await OpenClip();
        Assert.False(viewModel.ShowsClipProperties);
        viewModel.SelectClip(viewModel.Project.Tracks[0].Clips[0].Id, additive: false);
        Assert.True(viewModel.HasClipAudio);
        Assert.Equal("clip.mp4", viewModel.ClipName);
        var steps = viewModel.Document.History.UndoCount;

        viewModel.ClipVolumePercent = 40;
        viewModel.ClipVolumePercent = 30;
        viewModel.ClipFadeInSeconds = 0.5m;
        viewModel.ClipFadeOutSeconds = 0.25m;

        Assert.Equal(steps + 3, viewModel.Document.History.UndoCount);
        var audio = viewModel.Project.Tracks[1].Clips[0];
        Assert.Equal((0.3, Seconds(0.5), Seconds(0.25)), (audio.Volume, audio.FadeIn, audio.FadeOut));
        Assert.Equal(1, viewModel.Project.Tracks[0].Clips[0].Volume);
        var mixed = Assert.Single(viewModel.AudioTimeline.Tracks[0].Clips);
        Assert.Equal((0.3, Seconds(0.5), Seconds(0.25)), (mixed.Volume, mixed.FadeIn, mixed.FadeOut));

        viewModel.Document.History.Undo();
        Assert.Equal(0m, viewModel.ClipFadeOutSeconds);
        viewModel.Document.History.Undo();
        viewModel.Document.History.Undo();
        Assert.Equal(100, viewModel.ClipVolumePercent);
        Assert.Equal(1, Assert.Single(viewModel.AudioTimeline.Tracks[0].Clips).Volume);
        viewModel.Document.History.Redo();
        Assert.Equal(30, viewModel.ClipVolumePercent);
    }

    [Fact]
    public async Task Clip_values_stay_in_range_and_other_selections_explain_why_there_are_no_controls()
    {
        var viewModel = await OpenClip();
        await viewModel.ImportAsync([_photo, _tone], addToTimeline: true);
        var audio = viewModel.Project.Tracks[1].Clips;
        viewModel.SelectClip(audio[0].Id, additive: false);

        viewModel.ClipVolumePercent = 900;
        viewModel.ClipFadeInSeconds = 60m;

        Assert.Equal(200, viewModel.ClipVolumePercent);
        Assert.Equal(viewModel.Project.Tracks[1].Clips[0].Duration, viewModel.Project.Tracks[1].Clips[0].FadeIn);

        viewModel.SelectClip(audio[1].Id, additive: true);
        Assert.False(viewModel.HasClipAudio);
        Assert.Equal(Localizer.Instance["Clip_SelectOne"], viewModel.ClipAudioHint);
        var steps = viewModel.Document.History.UndoCount;
        viewModel.ClipVolumePercent = 10;
        Assert.Equal(steps, viewModel.Document.History.UndoCount);

        viewModel.ClearSelection();
        viewModel.SelectClip(viewModel.Project.Tracks[0].Clips[1].Id, additive: false);
        Assert.True(viewModel.ShowsClipProperties);
        Assert.Equal(Localizer.Instance["Clip_NoAudio"], viewModel.ClipAudioHint);
    }

    private static MediaTime Seconds(double value) => MediaTime.FromSeconds(value);

    [Fact]
    public async Task Split_at_the_playhead_cuts_video_and_linked_audio_and_undo_restores_them()
    {
        var viewModel = await OpenClip();
        viewModel.SeekTo(Seconds(1));

        viewModel.SplitAtPlayheadCommand.Execute(null);

        var video = viewModel.Project.Tracks[0].Clips;
        var audio = viewModel.Project.Tracks[1].Clips;
        Assert.Equal(2, video.Length);
        Assert.Equal(2, audio.Length);
        Assert.Equal(Seconds(1), video[0].Duration);
        Assert.Equal(Seconds(1), video[1].Start);
        Assert.Equal(Seconds(1), video[1].SourceIn);
        Assert.Equal(video[0].End, video[1].Start);

        viewModel.Document.History.Undo();

        Assert.Single(viewModel.Project.Tracks[0].Clips);
        Assert.Single(viewModel.Project.Tracks[1].Clips);
    }

    [Fact]
    public async Task Repeated_splits_land_exactly_on_frames_and_keep_the_total_duration()
    {
        var viewModel = await OpenClip();
        var total = viewModel.Project.Duration;
        for (var frame = 3; frame < 45; frame += 4)
        {
            viewModel.SeekTo(viewModel.Rate.FrameToTime(frame));
            viewModel.SplitAtPlayheadCommand.Execute(null);
        }

        var clips = viewModel.Project.Tracks[0].Clips;
        Assert.True(clips.Length > 10);
        Assert.All(clips, c => Assert.Equal(0, c.Start.Ticks % viewModel.Rate.FrameDuration.Ticks));
        Assert.Equal(total, clips.Sum(c => c.Duration.Ticks) is var sum ? new MediaTime(sum) : default);
        for (var i = 1; i < clips.Length; i++)
        {
            Assert.Equal(clips[i - 1].End, clips[i].Start);
            Assert.Equal(clips[i - 1].SourceOut, clips[i].SourceIn);
        }
    }

    [Fact]
    public async Task Split_with_nothing_under_the_playhead_explains_it()
    {
        var viewModel = await OpenClip();
        viewModel.SeekTo(Seconds(0));
        viewModel.SplitAtPlayheadCommand.Execute(null);
        Assert.Single(viewModel.Project.Tracks[0].Clips);
        Assert.NotEmpty(viewModel.StatusMessage);
    }

    [Fact]
    public async Task Delete_removes_the_linked_pair_and_ripple_delete_closes_the_gap()
    {
        var viewModel = await OpenClip();
        viewModel.SeekTo(Seconds(1));
        viewModel.SplitAtPlayheadCommand.Execute(null);
        var first = viewModel.Project.Tracks[0].Clips[0];
        viewModel.SelectClip(first.Id, additive: false);

        viewModel.RippleDeleteSelectedCommand.Execute(null);

        var video = Assert.Single(viewModel.Project.Tracks[0].Clips);
        Assert.Equal(MediaTime.Zero, video.Start);
        var audio = Assert.Single(viewModel.Project.Tracks[1].Clips);
        Assert.Equal(MediaTime.Zero, audio.Start);
        Assert.False(viewModel.HasSelection);

        viewModel.Document.History.Undo();
        Assert.Equal(2, viewModel.Project.Tracks[0].Clips.Length);

        viewModel.SelectClip(first.Id, additive: false);
        viewModel.DeleteSelectedCommand.Execute(null);
        Assert.Equal(Seconds(1), Assert.Single(viewModel.Project.Tracks[0].Clips).Start);
    }

    [Fact]
    public async Task Separate_audio_lets_the_video_be_deleted_without_the_audio()
    {
        var viewModel = await OpenClip();
        var video = viewModel.Project.Tracks[0].Clips[0];
        viewModel.SelectClip(video.Id, additive: false);

        viewModel.SeparateAudioCommand.Execute(null);
        viewModel.DeleteSelectedCommand.Execute(null);

        Assert.Empty(viewModel.Project.Tracks[0].Clips);
        var audio = Assert.Single(viewModel.Project.Tracks[1].Clips);
        Assert.Null(audio.LinkedClipId);
    }

    [Fact]
    public async Task Moving_snaps_to_the_playhead_and_to_neighbor_edges_and_never_overlaps()
    {
        var viewModel = await OpenClip();
        viewModel.SeekTo(Seconds(1));
        viewModel.SplitAtPlayheadCommand.Execute(null);
        var second = viewModel.Project.Tracks[0].Clips[1];
        viewModel.SelectClip(second.Id, additive: false);

        var (edit, applied) = viewModel.PlanMove(Seconds(-0.45), second.Id, null);
        Assert.True(edit.IsEmpty || applied.Ticks >= 0);
        Assert.Equal(MediaTime.Zero, applied);

        viewModel.SeekTo(Seconds(1.5));
        var (rightEdit, rightApplied) = viewModel.PlanMove(Seconds(0.54), second.Id, null);
        Assert.Equal(viewModel.Playhead - second.Start, rightApplied);
        viewModel.ApplyEdit(rightEdit, "Cmd_MoveClips");
        Assert.Equal(viewModel.Playhead, viewModel.Project.Tracks[0].Clips[1].Start);
        Assert.Equal(viewModel.Playhead, viewModel.Project.Tracks[1].Clips[1].Start);
    }

    [Fact]
    public async Task Trimming_snaps_and_stays_inside_the_source()
    {
        var viewModel = await OpenClip();
        var clip = viewModel.Project.Tracks[0].Clips[0];
        viewModel.SeekTo(Seconds(1));

        viewModel.ApplyEdit(viewModel.PlanTrim(clip.Id, TrimEdge.End, Seconds(1.03)), "Cmd_TrimClip");
        var trimmed = viewModel.Project.Tracks[0].Clips[0];
        Assert.Equal(Seconds(1), trimmed.Duration);
        Assert.Equal(Seconds(1), viewModel.Project.Tracks[1].Clips[0].Duration);

        viewModel.ApplyEdit(viewModel.PlanTrim(clip.Id, TrimEdge.End, Seconds(30)), "Cmd_TrimClip");
        Assert.Equal(Seconds(2), viewModel.Project.Tracks[0].Clips[0].Duration);
    }

    [Fact]
    public async Task Zoom_commands_change_the_scale_and_fit_shows_the_whole_project()
    {
        var viewModel = await OpenClip();
        viewModel.TimelineWidth = 1000;
        var before = viewModel.Viewport.PixelsPerSecond;

        viewModel.ZoomInCommand.Execute(null);
        Assert.True(viewModel.Viewport.PixelsPerSecond > before);
        viewModel.ZoomOutCommand.Execute(null);
        viewModel.ZoomOutCommand.Execute(null);
        Assert.True(viewModel.Viewport.PixelsPerSecond < before);

        viewModel.FitTimelineCommand.Execute(null);
        Assert.Equal(MediaTime.Zero, viewModel.Viewport.Origin);
        Assert.True(viewModel.Viewport.ToX(viewModel.Project.Duration) <= 1000);
    }

    [Fact]
    public async Task Audio_waveforms_are_built_in_the_background_cached_and_invalidated_on_relink()
    {
        var viewModel = await OpenClip();
        await viewModel.ImportAsync([_tone], addToTimeline: true);
        var media = viewModel.Project.Media.Single(m => m.Path == _tone);
        var raised = 0;
        viewModel.TimelineChanged += (_, _) => Interlocked.Increment(ref raised);

        Assert.Null(viewModel.WaveformOf(media));
        WaitUntil(() => viewModel.WaveformOf(media) is not null);

        var waveform = viewModel.WaveformOf(media)!;
        Assert.True(File.Exists(waveform.Path));
        Assert.StartsWith(Path.Combine(_root, ".cache", "lienzo", "waveforms"), waveform.Path, StringComparison.Ordinal);
        Assert.True(raised > 0);
        Assert.Contains(waveform.Max, value => value > 0.05f);
        Assert.Equal(waveform.BucketCount, waveform.Min.Length);
        Assert.Equal(waveform.BucketCount, waveform.Max.Length);

        var moved = Path.Combine(_root, "tone-relinked.wav");
        File.Copy(media.Path, moved);
        var before = raised;
        media.Path = moved;
        Assert.Null(viewModel.WaveformOf(media));
        WaitUntil(() => viewModel.WaveformOf(media) is not null);

        var relinked = viewModel.WaveformOf(media)!;
        Assert.NotEqual(waveform.Path, relinked.Path);
        Assert.True(raised > before);
    }

    [Fact]
    public async Task Clip_thumbnails_are_built_in_the_background_and_cached()
    {
        var viewModel = await OpenClip();
        var media = viewModel.Project.Media[0];
        var raised = 0;
        viewModel.TimelineChanged += (_, _) => Interlocked.Increment(ref raised);

        Assert.Null(viewModel.FilmstripOf(media));
        WaitUntil(() => viewModel.FilmstripOf(media) is not null);

        var strip = viewModel.FilmstripOf(media)!;
        Assert.Equal(2, strip.Count);
        Assert.True(File.Exists(strip.Path));
        Assert.StartsWith(_root, strip.Path, StringComparison.Ordinal);
        Assert.True(raised > 0);
        Assert.Equal(1, strip.TileAt(Seconds(1.5)));
    }
}
