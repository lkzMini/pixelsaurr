using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Speech;

namespace Pixelsaurr.App.ViewModels;

/// <summary>One subtitle in the list, with the words that can be corrected.</summary>
public sealed class SubtitleRow(VideoDocumentViewModel owner, Clip clip) : ObservableObject
{
    public Clip Clip { get; private set; } = clip;

    public string Time => owner.Rate.Timecode(Clip.Start);

    public string Text
    {
        get => Clip.Title?.Text ?? string.Empty;
        set => owner.SetSubtitleText(Clip.Id, value ?? string.Empty);
    }

    public IRelayCommand GoCommand => new RelayCommand(() => owner.SeekTo(Clip.Start));

    public IRelayCommand RemoveCommand => new RelayCommand(() => owner.RemoveSubtitle(Clip.Id));

    public void Show(Clip clip)
    {
        if (Clip != clip)
        {
            Clip = clip;
            OnPropertyChanged(nameof(Time));
            OnPropertyChanged(nameof(Text));
        }
    }
}

/// <summary>Subtitles written from the voice, on this computer, and corrected by hand. They are titles on a row of their own.</summary>
public sealed partial class VideoDocumentViewModel
{
    private static readonly string[] SpeechLanguages = ["es", "en"];

    private IReadOnlyList<SubtitleRow> _subtitleRows = [];
    private CancellationTokenSource? _subtitling;
    private int? _speechLanguage;

    private Track? SubtitleTrack => _document.Tracks.FirstOrDefault(t => t.IsSubtitles);

    public IReadOnlyList<SubtitleRow> SubtitleRows => _subtitleRows;

    public bool HasSubtitles => _subtitleRows.Count > 0;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Bound from the view.")]
    public IReadOnlyList<string> SubtitleLanguageNames => [Loc["Subtitles_Spanish"], Loc["Subtitles_English"]];

    /// <summary>The language spoken in the video; at first, the one of the interface.</summary>
    public int SubtitleLanguageIndex
    {
        get => _speechLanguage ?? (Loc.Culture.TwoLetterISOLanguageName == "es" ? 0 : 1);
        set
        {
            if (value >= 0)
            {
                _speechLanguage = value;
                OnPropertyChanged();
            }
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Bound from the view.")]
    public IReadOnlyList<string> SubtitleModelNames =>
        [Loc.Format("Subtitles_Fast", Megabytes(SpeechModel.Base)), Loc.Format("Subtitles_Better", Megabytes(SpeechModel.Small))];

    [ObservableProperty]
    public partial int SubtitleModelIndex { get; set; }

    [ObservableProperty]
    public partial bool IsSubtitling { get; private set; }

    /// <summary>0 to 1.</summary>
    [ObservableProperty]
    public partial double SubtitleProgress { get; private set; }

    [ObservableProperty]
    public partial string SubtitleStatus { get; private set; } = string.Empty;

    public bool IsSubtitleSelected => TitleSelection is { Track.IsSubtitles: true };

    [RelayCommand]
    private void CancelSubtitles() => _subtitling?.Cancel();

    [RelayCommand]
    private async Task GenerateSubtitles()
    {
        if (IsSubtitling || IsRecordingBusy)
        {
            return;
        }

        if (SilenceTrack is not { } voice)
        {
            SubtitleStatus = Loc["Silence_NoSound"];
            return;
        }

        var model = SpeechModel.All[Math.Clamp(SubtitleModelIndex, 0, SpeechModel.All.Count - 1)];
        var language = SpeechLanguages[SubtitleLanguageIndex];
        var speech = _services.Media.Speech;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_whileOpen);
        _subtitling = cancel;
        IsSubtitling = true;
        SubtitleProgress = 0;
        try
        {
            if (!speech.HasModel(model))
            {
                if (!await Dialogs.ConfirmAsync(Loc["Subtitles_DownloadTitle"], Loc.Format("Subtitles_DownloadMessage", Megabytes(model)),
                    Loc["Subtitles_Download"], Loc["Tip_SubtitlesDownload"]))
                {
                    SubtitleStatus = string.Empty;
                    return;
                }

                SubtitleStatus = Loc["Subtitles_Downloading"];
                await speech.DownloadAsync(model, Progress(), cancel.Token);
            }

            SubtitleStatus = Loc["Silence_Listening"];
            float[]? levels;
            while ((levels = LevelsOf(voice)) is null)
            {
                await EnvelopesReady.WaitAsync(cancel.Token);
            }

            var spoken = Silences.Speech(levels);
            var index = Tracks.Where(t => t.Kind == TrackKind.Audio).ToList().IndexOf(voice);
            var sound = AudioTimeline.From(_document).Alone(index);
            var duration = _document.Duration;
            var backend = _services.Media.Backend;
            var samples = await Task.Run(() => SpeechAudio.Render(sound, duration, backend.OpenAudio, cancel.Token), cancel.Token);

            SubtitleProgress = 0;
            SubtitleStatus = Loc["Subtitles_Writing"];
            var lines = await speech.TranscribeAsync(model, samples, language, Progress(), cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            var tidy = SpeechAudio.Tidy(lines, spoken, duration.TotalSeconds);
            if (tidy.Count == 0)
            {
                SubtitleStatus = Loc["Subtitles_Nothing"];
                return;
            }

            ShowSubtitles(tidy);
            SubtitleStatus = Loc.Format("Subtitles_Done", _subtitleRows.Count);
        }
        catch (OperationCanceledException)
        {
            SubtitleStatus = string.Empty;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error("Writing subtitles", ex);
            SubtitleStatus = string.Empty;
            await Dialogs.ShowMessageAsync(Loc["Subtitles_FailedTitle"], Loc.Format("Subtitles_Failed", ex.Message));
        }
        finally
        {
            _subtitling = null;
            IsSubtitling = false;
        }

        Progress<double> Progress() => new(value => PostToUi(() => SubtitleProgress = value));
    }

    private static string Megabytes(SpeechModel model) => string.Create(Loc.Culture, $"{model.Bytes / 1_000_000.0:0} MB");

    private TitleSettings SubtitleStyle() => (SubtitleTrack?.Clips is [{ Title: { } look }, ..] ? look : null) ?? new TitleSettings
    {
        FontFamily = DefaultTitleFont(),
        FontSize = Math.Clamp(Math.Round(_document.Settings.Height * 48 / 1080.0), 8, 2000),
        Y = 0.9,
        Shadow = false,
        Border = true,
    };

    /// <summary>Puts the lines on the subtitles row, in place of the ones there, keeping their look.</summary>
    private void ShowSubtitles(IReadOnlyList<SpokenLine> lines)
    {
        var style = SubtitleStyle();
        var steps = new List<IUndoableCommand>();
        var track = EnsureSubtitleTrack(steps);
        var media = SubtitleMedia(steps);
        var clips = new List<Clip>();
        foreach (var line in lines)
        {
            var start = Rate.SnapToFrame(MediaTime.FromSeconds(line.Start));
            start = clips.Count > 0 ? MediaTime.Max(start, clips[^1].End) : start;
            var length = MediaTime.Max(Rate.SnapToFrame(MediaTime.FromSeconds(line.End)) - start, Rate.FrameDuration);
            clips.Add(new Clip(Guid.NewGuid(), media.Id, start, MediaTime.Zero, length) { Title = style with { Text = line.Text } });
        }

        steps.Add(new TimelineEditCommand(_document, TimelineEditor.SetSubtitles(track, clips), "Cmd_Subtitles"));
        Execute(new CompositeCommand("Cmd_Subtitles", steps));
    }

    private Track EnsureSubtitleTrack(List<IUndoableCommand> steps)
    {
        if (SubtitleTrack is { } track)
        {
            return track;
        }

        track = new Track(TrackKind.Video, Loc["Subtitles_Track"]) { IsSubtitles = true };
        var index = _document.Tracks.ToList().FindLastIndex(t => t.Kind == TrackKind.Video) + 1;
        steps.Add(new InsertItemCommand<Track>(_document.Tracks, index, track, "Cmd_Subtitles"));
        return track;
    }

    private MediaReference SubtitleMedia(List<IUndoableCommand> steps)
    {
        if (SubtitleTrack?.Clips is [var first, ..] && _document.FindMedia(first.MediaId) is { } existing)
        {
            return existing;
        }

        var media = new MediaReference(MediaKind.Title, string.Empty);
        steps.Add(new InsertItemCommand<MediaReference>(_document.Media, _document.Media.Count, media, "Cmd_Subtitles"));
        return media;
    }

    /// <summary>A line written by hand, from the playhead until the next one or for a while.</summary>
    [RelayCommand]
    private void AddSubtitle()
    {
        var style = SubtitleStyle() with { Text = Loc["Title_DefaultText"] };
        var start = MediaTime.Max(Rate.SnapToFrame(Playhead), MediaTime.Zero);
        var clips = SubtitleTrack?.Clips ?? [];
        if (clips.Any(c => c.Contains(start)))
        {
            SubtitleStatus = Loc["Subtitles_Taken"];
            return;
        }

        var end = clips.Where(c => c.Start > start).Select(c => c.Start).Append(start + MediaTime.FromSeconds(2)).Min();
        var steps = new List<IUndoableCommand>();
        var track = EnsureSubtitleTrack(steps);
        var media = SubtitleMedia(steps);
        var clip = new Clip(Guid.NewGuid(), media.Id, start, MediaTime.Zero, end - start) { Title = style };
        steps.Add(new TimelineEditCommand(_document, TimelineEditor.SetSubtitles(track, [.. clips, clip]), "Cmd_Subtitles"));
        Execute(new CompositeCommand("Cmd_Subtitles", steps));
    }

    public void SetSubtitleText(Guid clipId, string text)
    {
        if (_document.FindClip(clipId) is { Clip: { Title: { } title } } && title.Text != text)
        {
            SetClipValue(clipId, "Title.Text", title.Text, text, (c, v) => c with { Title = c.Title! with { Text = v } }, "Cmd_EditTitle");
        }
    }

    public void RemoveSubtitle(Guid clipId)
    {
        if (SubtitleTrack is { } track)
        {
            ApplyEdit(TimelineEditor.SetSubtitles(track, [.. track.Clips.Where(c => c.Id != clipId)]), "Cmd_Subtitles");
        }
    }

    /// <summary>Gives every subtitle the font, size, colors and place of the selected one.</summary>
    [RelayCommand]
    private void ApplyStyleToSubtitles()
    {
        if (TitleSelection is { Track: { IsSubtitles: true } track, Clip.Title: { } style })
        {
            ApplyEdit(
                TimelineEditor.SetSubtitles(track, [.. track.Clips.Select(c => c with { Title = style with { Text = c.Title?.Text ?? string.Empty } })]),
                "Cmd_EditTitle");
        }
    }

    /// <summary>The same rows while there are as many, so that the box being typed in stays.</summary>
    private void RefreshSubtitles()
    {
        var clips = SubtitleTrack?.Clips ?? [];
        if (clips.Length == _subtitleRows.Count)
        {
            for (var i = 0; i < clips.Length; i++)
            {
                _subtitleRows[i].Show(clips[i]);
            }
        }
        else
        {
            _subtitleRows = [.. clips.Select(c => new SubtitleRow(this, c))];
            OnPropertyChanged(nameof(SubtitleRows));
            OnPropertyChanged(nameof(HasSubtitles));
        }

        OnPropertyChanged(nameof(VoiceChoices));
        OnPropertyChanged(nameof(SilenceTrack));
    }
}
