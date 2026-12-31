using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Export;
using Pixelsaurr.Media.FFmpeg;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Exporting: asks how and where, then makes the file from a copy of the timeline while the project goes on being edited.</summary>
public sealed partial class VideoDocumentViewModel
{
    /// <summary>Time needed before guessing how much is left.</summary>
    private static readonly TimeSpan GuessAfter = TimeSpan.FromSeconds(3);

    private CancellationTokenSource? _exportCancellation;
    private Task _exportTask = Task.CompletedTask;
    private Stopwatch? _pictureTime;
    private double _pictureStart;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsExport))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    public partial bool IsExporting { get; private set; }

    /// <summary>0 to 100.</summary>
    [ObservableProperty]
    public partial double ExportPercent { get; private set; }

    [ObservableProperty]
    public partial string ExportText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ExportDetail { get; private set; } = string.Empty;

    /// <summary>The last finished file, until its message is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsExport), nameof(HasExportedFile))]
    public partial string? ExportedPath { get; private set; }

    public bool HasExportedFile => ExportedPath is not null;

    public bool ShowsExport => IsExporting || HasExportedFile;

    public override bool HasBackgroundWork => IsExporting;

    public override Task StopBackgroundWorkAsync()
    {
        _exportCancellation?.Cancel();
        return _exportTask;
    }

    private bool CanExport => !IsExporting && !IsRecordingBusy && !IsTimelineEmpty;

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task Export()
    {
        PausePlayback();
        if (await FFmpegExecutable.FindWorkingAsync(_services.Settings.FfmpegPath) is not { } ffmpeg)
        {
            await Dialogs.ShowMessageAsync(Loc["Error_ExportTitle"], Loc["ExportError_FfmpegMissing"]);
            return;
        }

        if (MissingFiles().Count > 0)
        {
            await OfferRelinkAsync();
            if (MissingFiles() is { Count: > 0 } missing)
            {
                await Dialogs.ShowMessageAsync(Loc["Error_ExportTitle"], Loc.Format("ExportError_MissingFiles", string.Join(Environment.NewLine, missing)));
                return;
            }
        }

        var dialog = new ExportVideoViewModel(_document.Settings, _document.Duration, ExportSource.From(_document, FinalSound()).IsAudible);
        if (await Dialogs.ShowDialogAsync(dialog) is not { } settings)
        {
            return;
        }

        var extension = ExportSettings.Extension(settings.Format);
        if (await Dialogs.PickSaveFileAsync(_document.Title, extension, Loc["VideoExportFormat_" + settings.Format]) is not { } path)
        {
            return;
        }

        await ExportToAsync(settings, ffmpeg, WithExtension(path, extension));
    }

    /// <summary>Runs <paramref name="action"/> once no export can be reading the files it touches.</summary>
    private void AfterExport(Action action)
    {
        if (_exportTask.IsCompleted)
        {
            action();
        }
        else
        {
            _exportTask.ContinueWith(_ => action(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    [RelayCommand]
    private void CancelExport() => _exportCancellation?.Cancel();

    [RelayCommand]
    private void CloseExportMessage() => ExportedPath = null;

    [RelayCommand]
    private Task PlayExported() => OpenAsync(ExportedPath);

    [RelayCommand]
    private Task OpenExportFolder() => OpenAsync(Path.GetDirectoryName(ExportedPath));

    private async Task OpenAsync(string? path)
    {
        if (path is not null && !await Dialogs.OpenWithSystemAsync(path))
        {
            await Dialogs.ShowMessageAsync(Loc["Error_Title"], Loc.Format("Error_FileNotFound", path));
        }
    }

    /// <summary>Makes the file and says how it went; never fails.</summary>
    public Task ExportToAsync(ExportSettings settings, string ffmpeg, string path) => _exportTask = RunExportAsync(settings, ffmpeg, path);

    private async Task RunExportAsync(ExportSettings settings, string ffmpeg, string path)
    {
        using var cancellation = new CancellationTokenSource();
        _exportCancellation = cancellation;
        ExportedPath = null;
        ExportPercent = 0;
        ExportText = Loc["VideoExport_Preparing"];
        ExportDetail = Path.GetFileName(path);
        _pictureTime = null;
        IsExporting = true;
        try
        {
            await SoundMeasuredAsync(cancellation.Token);
            var source = ExportSource.From(_document, FinalSound());
            var cache = Path.Combine(_services.CacheDirectory, "exports");
            var exporter = _services.CreateExporter();
            var progress = new ExportReporter(p => PostToUi(() => ShowProgress(p)));
            var result = await Task.Run(() => exporter.ExportAsync(source, settings, ffmpeg, path, cache, progress, cancellation.Token), cancellation.Token);
            IsExporting = false;
            Log.Info($"Exported {settings.Format} {settings.Width}x{settings.Height} with {result.Encoder ?? "no picture"}");
            ExportText = Loc.Format("VideoExport_Done", Path.GetFileName(path));
            ExportDetail = Describe(settings, result, path);
            ExportedPath = path;
            StatusMessage = string.Empty;
            if (result.UnreadableFiles.Count > 0)
            {
                await Dialogs.ShowMessageAsync(
                    Loc["Warning_Title"], Loc.Format("VideoExport_Unreadable", string.Join(Environment.NewLine, result.UnreadableFiles.Select(Path.GetFileName))));
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            StatusMessage = Loc["VideoExport_Cancelled"];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error($"Exporting {path}", ex);
            IsExporting = false;
            await Dialogs.ShowMessageAsync(Loc["Error_ExportTitle"], ErrorMessages.ForExport(ex, path));
        }
        finally
        {
            IsExporting = false;
            _exportCancellation = null;
        }
    }

    /// <summary>Everything that is heard, with its effects: neither "hear it without changes" nor muting while recording belong in the file.</summary>
    private AudioTimeline FinalSound() => AudioTimeline.From(
        _document, profileOf: path => _profiles.GetValueOrDefault(path), loudnessOf: path => _envelopes.GetValueOrDefault(path));

    /// <summary>Improved rows are heard without their effects until their files are measured; an export cannot leave that out.</summary>
    private async Task SoundMeasuredAsync(CancellationToken cancellationToken)
    {
        Task ready;
        do
        {
            ready = ProfilesReady;
            await ready.WaitAsync(cancellationToken);
        }
        while (ready != ProfilesReady);

        MeasureVoices();
        await EnvelopesReady.WaitAsync(cancellationToken);
    }

    private List<string> MissingFiles() =>
        [.. _document.Tracks.SelectMany(t => t.Clips).Select(c => _document.FindMedia(c.MediaId)).OfType<MediaReference>()
            .Distinct().Where(m => !m.Exists).Select(m => Path.GetFileName(m.Path))];

    /// <summary>The name typed may carry another extension or none, and the save dialog only asked about replacing that one.</summary>
    private static string WithExtension(string path, string extension)
    {
        if (string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        var free = path + extension;
        for (var number = 2; File.Exists(free); number++)
        {
            free = $"{path} ({number}){extension}";
        }

        return free;
    }

    private void ShowProgress(ExportProgress progress)
    {
        if (!IsExporting)
        {
            return;
        }

        ExportPercent = progress.Fraction * 100;
        if (progress.Stage == ExportStage.Sound)
        {
            ExportText = Loc["VideoExport_MakingSound"];
            return;
        }

        if (_pictureTime is null)
        {
            _pictureTime = Stopwatch.StartNew();
            _pictureStart = progress.Fraction;
        }

        var text = Loc.Format("VideoExport_MakingPicture", (int)ExportPercent);
        var made = progress.Fraction - _pictureStart;
        if (_pictureTime.Elapsed > GuessAfter && made > 0.005)
        {
            var left = _pictureTime.Elapsed * ((1 - progress.Fraction) / made);
            text += " · " + (left.TotalMinutes < 1 ? Loc["VideoExport_LessThanAMinute"] : Loc.Format("VideoExport_MinutesLeft", (int)Math.Ceiling(left.TotalMinutes)));
        }

        ExportText = text;
    }

    private static string Describe(ExportSettings settings, ExportResult result, string path)
    {
        var size = FormatBytes(new FileInfo(path).Length);
        return !settings.HasVideo ? size
            : $"{settings.Width} × {settings.Height} · {size} · {Loc[result.UsedHardware ? "VideoExport_ByCard" : "VideoExport_ByProcessor"]}";
    }

    /// <summary>Passes on only the steps that can be seen: the sound reports many times a second.</summary>
    private sealed class ExportReporter(Action<ExportProgress> show) : IProgress<ExportProgress>
    {
        private const double Step = 0.002;
        private ExportProgress? _last;

        public void Report(ExportProgress value)
        {
            if (_last is { } last && last.Stage == value.Stage && Math.Abs(value.Fraction - last.Fraction) < Step)
            {
                return;
            }

            _last = value;
            show(value);
        }
    }
}
