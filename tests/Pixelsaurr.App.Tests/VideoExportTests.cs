using Pixelsaurr.App.Services;
using Pixelsaurr.App.ViewModels;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;

namespace Pixelsaurr.App.Tests;

public class ExportVideoViewModelTests
{
    private static ExportVideoViewModel Dialog(int width = 1920, int height = 1080, bool isAudible = true) =>
        new(new VideoSettings(width, height, FrameRate.Fps25), MediaTime.FromSeconds(75), isAudible);

    private static ExportSettings? Accepted(ExportVideoViewModel dialog)
    {
        ExportSettings? result = null;
        dialog.CloseRequested += (_, settings) => result = settings;
        dialog.AcceptCommand.Execute(null);
        return result;
    }

    [Fact]
    public void Each_preset_gives_its_format_and_size()
    {
        var expected = new[]
        {
            (ExportFormat.Mp4, 1920, 1080), (ExportFormat.Mp4, 1280, 720), (ExportFormat.WebM, 1920, 1080), (ExportFormat.Mp3, 1920, 1080),
        };

        for (var i = 0; i < expected.Length; i++)
        {
            var dialog = Dialog();
            dialog.SelectedPreset = dialog.Presets[i];
            var settings = Accepted(dialog)!;

            Assert.Equal(expected[i], (settings.Format, settings.Width, settings.Height));
            Assert.Equal((FrameRate.Fps25, ExportQuality.Good, null, true), (settings.Rate, settings.Quality, settings.VideoKilobits, settings.UseHardware));
        }
    }

    [Fact]
    public void The_suggested_preset_does_not_enlarge_a_small_project()
    {
        Assert.Equal(1080, Dialog().SelectedPreset!.ShortSide);

        var small = Dialog(1280, 720);
        Assert.Equal(720, small.SelectedPreset!.ShortSide);
        Assert.Empty(small.Note);
        small.SelectedPreset = small.Presets[0];
        Assert.NotEmpty(small.Note);
    }

    [Fact]
    public void Advanced_options_reach_the_export_and_mark_the_preset_they_match()
    {
        var dialog = Dialog();
        dialog.Size = dialog.Sizes.First(s => s.Value == 480);
        Assert.Null(dialog.SelectedPreset);
        dialog.Size = dialog.Sizes.First(s => s.Value == 720);
        Assert.Same(dialog.Presets[1], dialog.SelectedPreset);

        dialog.Size = dialog.Sizes[^1];
        dialog.CustomHeight = 361;
        dialog.Rate = dialog.Rates.First(r => r.Value == FrameRate.Fps50);
        dialog.Quality = dialog.Qualities[^1];
        dialog.VideoMegabits = 2.5;
        dialog.SoundQuality = dialog.SoundQualities[0];
        dialog.UseHardware = false;

        Assert.True(dialog.HasFixedRate && dialog.HasCustomHeight);
        Assert.Equal(new ExportSettings(ExportFormat.Mp4, 642, 360, FrameRate.Fps50, ExportQuality.Good, 2500, 128, false), Accepted(dialog));
    }

    [Fact]
    public void Only_the_sound_of_a_silent_project_is_not_offered()
    {
        var dialog = Dialog(isAudible: false);
        dialog.SelectedPreset = dialog.Presets[3];

        Assert.False(dialog.CanExport);
        Assert.NotEmpty(dialog.Note);
        Assert.Null(Accepted(dialog));
    }
}

public sealed partial class VideoDocumentViewModelTests
{
    private static readonly ExportSettings Quick = new(ExportFormat.Mp4, 320, 240, FrameRate.Fps25, UseHardware: false);

    /// <summary>Takes a few seconds: long enough to do something else meanwhile.</summary>
    private static readonly ExportSettings Slow = new(ExportFormat.WebM, 3840, 2160, FrameRate.Fps60, ExportQuality.Best, UseHardware: false);

    private string ExportAs(ExportSettings settings, string name)
    {
        _dialogs.DialogAnswers[typeof(ExportVideoViewModel)] = _ => settings;
        return _dialogs.ExportPath = Path.Combine(_root, name);
    }

    private void AssertNothingHalfMade() =>
        Assert.Empty(Directory.EnumerateFiles(_root, "*.part", SearchOption.AllDirectories));

    [Fact]
    public async Task A_project_is_exported_in_the_background_and_can_be_opened()
    {
        var viewModel = await OpenClip();
        var path = ExportAs(Quick, "film");
        var percents = new List<double>();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(viewModel.ExportPercent))
            {
                percents.Add(viewModel.ExportPercent);
            }
        };

        Assert.Same(viewModel.ExportCommand, _main.ActiveExport);
        await viewModel.ExportCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Messages);
        Assert.Equal(path + ".mp4", viewModel.ExportedPath);
        Assert.False(viewModel.IsExporting);
        Assert.NotEmpty(percents);
        using (var made = _services.Media.Backend.OpenVideo(path + ".mp4", new VideoDecodeOptions(320, 240)))
        {
            Assert.NotNull(made);
        }

        await viewModel.PlayExportedCommand.ExecuteAsync(null);
        await viewModel.OpenExportFolderCommand.ExecuteAsync(null);
        Assert.Equal([path + ".mp4", _root], _dialogs.Opened);
        viewModel.CloseExportMessageCommand.Execute(null);
        Assert.False(viewModel.ShowsExport);
        AssertNothingHalfMade();
    }

    [Fact]
    public async Task An_export_waits_for_the_effects_and_ignores_the_comparison()
    {
        var viewModel = NewProject();
        await viewModel.ImportAsync([_tone], addToTimeline: true);
        var wav = new ExportSettings(ExportFormat.Wav, 320, 240, FrameRate.Fps25);
        var plain = ExportAs(wav, "plain.wav");
        await viewModel.ExportCommand.ExecuteAsync(null);

        viewModel.ShowEnhancementCommand.Execute(null);
        viewModel.Normalizes = true;
        viewModel.TargetDecibels = -12;
        viewModel.HearOriginal = true;
        var improved = ExportAs(wav, "improved.wav");
        await viewModel.ExportCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.Messages);
        Assert.True(viewModel.HearOriginal);
        Assert.True(Loudest(improved) > Loudest(plain) * 1.3, $"{Loudest(plain)} → {Loudest(improved)}");

        static int Loudest(string path)
        {
            var bytes = File.ReadAllBytes(path).AsSpan(200);
            var loudest = 0;
            foreach (var sample in System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes[..(bytes.Length / 2 * 2)]))
            {
                loudest = Math.Max(loudest, Math.Abs((int)sample));
            }

            return loudest;
        }
    }

    [Fact]
    public async Task A_cancelled_export_leaves_nothing()
    {
        var viewModel = await OpenClip();
        var path = ExportAs(Slow, "film.webm");

        var export = viewModel.ExportCommand.ExecuteAsync(null);
        await Eventually(() => viewModel.ExportPercent > 5);
        Assert.False(viewModel.ExportCommand.CanExecute(null));
        await viewModel.ToggleRecordingCommand.ExecuteAsync(null);
        Assert.Equal(RecordingState.Idle, viewModel.RecordingState);
        viewModel.CancelExportCommand.Execute(null);
        await export;

        Assert.False(viewModel.ShowsExport);
        Assert.Empty(_dialogs.Messages);
        Assert.False(File.Exists(path));
        AssertNothingHalfMade();
        Assert.True(viewModel.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Closing_the_tab_asks_before_stopping_an_export()
    {
        var viewModel = await OpenClip();
        _dialogs.SaveChoices.Enqueue(SaveChangesChoice.DontSave);
        var path = ExportAs(Slow, "film.webm");
        var export = viewModel.ExportCommand.ExecuteAsync(null);
        await Eventually(() => viewModel.ExportPercent > 0);

        await _main.CloseTabCommand.ExecuteAsync(viewModel);
        Assert.False(await _main.ConfirmCloseAllAsync());
        Assert.Contains(viewModel, _main.Tabs);
        Assert.True(viewModel.IsExporting);
        Assert.Equal(2, _dialogs.StopExportQuestions);

        _dialogs.StopsExport = true;
        await _main.CloseTabCommand.ExecuteAsync(viewModel);
        Assert.DoesNotContain(viewModel, _main.Tabs);
        Assert.False(viewModel.IsExporting);
        Assert.False(File.Exists(path));
        AssertNothingHalfMade();
        await export;
    }

    [Fact]
    public async Task Saving_during_an_export_does_not_take_its_recordings_away()
    {
        var viewModel = NewProject();
        await Record(viewModel, Second);
        viewModel.StopRecording();
        await viewModel.ImportAsync([_clip], addToTimeline: true);
        var take = viewModel.Project.Media[0].Path;
        ExportAs(Slow, "film.webm");
        var export = viewModel.ExportCommand.ExecuteAsync(null);
        await Eventually(() => viewModel.ExportPercent > 0);

        Assert.True(await _main.SaveDocumentAsync(viewModel, saveAs: false));
        Assert.True(viewModel.IsExporting);
        Assert.True(File.Exists(take));
        Assert.NotEqual(take, viewModel.Project.Media[0].Path);

        viewModel.CancelExportCommand.Execute(null);
        await export;
        await Eventually(() => !File.Exists(take));
    }

    [Fact]
    public async Task Problems_are_explained_and_no_file_is_lost()
    {
        var viewModel = await OpenClip();
        var original = File.ReadAllBytes(_clip);
        ExportAs(Quick, "clip.mp4");
        await viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Contains("clip.mp4", Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(_clip));

        var settings = _services.Settings.Clone();
        settings.FfmpegPath = Path.Combine(_root, "no-ffmpeg");
        _services.UpdateSettings(settings);
        var film = ExportAs(Quick, "another ffmpeg does it.mp4");
        await viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Single(_dialogs.Messages);
        Assert.True(File.Exists(film));

        ExportAs(Quick, "film.mp4");
        viewModel.Project.Media[0].Path = Path.Combine(_root, "away", "clip.mp4");
        await viewModel.ExportCommand.ExecuteAsync(null);
        Assert.Contains("clip.mp4", _dialogs.Messages[^1].Message, StringComparison.Ordinal);
        Assert.Equal(2, _dialogs.Messages.Count);
        Assert.False(File.Exists(Path.Combine(_root, "film.mp4")));
    }

    [Fact]
    public void An_empty_timeline_cannot_be_exported() => Assert.False(NewProject().ExportCommand.CanExecute(null));
}
