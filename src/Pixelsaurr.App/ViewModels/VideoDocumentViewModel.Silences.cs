using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.App.ViewModels;

/// <summary>"Cut silences": finds the pauses of the voice, shows them on the timeline and takes them out in one step.</summary>
public sealed partial class VideoDocumentViewModel
{
    private readonly Dictionary<string, LoudnessEnvelope?> _envelopes = new(StringComparer.Ordinal);
    private Guid? _silenceTrack;

    /// <summary>Completes when the files asked for have had their loudness measured.</summary>
    public Task EnvelopesReady { get; private set; } = Task.CompletedTask;

    [ObservableProperty]
    public partial bool ShowsSilences { get; set; }

    /// <summary>0 to 100.</summary>
    [ObservableProperty]
    public partial double SilenceSensitivity { get; set; } = 50;

    [ObservableProperty]
    public partial decimal? SilenceMinimumSeconds { get; set; } = 0.6m;

    /// <summary>What "Cut" would take out, drawn on the timeline.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSilences))]
    public partial IReadOnlyList<TimeRange> SilencePreview { get; private set; } = [];

    [ObservableProperty]
    public partial string SilenceStatus { get; private set; } = string.Empty;

    public bool HasSilences => SilencePreview.Count > 0;

    public string SilenceSensitivityText => $"{SilenceSensitivity:0} %";

    public IReadOnlyList<Track> VoiceChoices => [.. Tracks.Where(t => t.Kind == TrackKind.Audio && !t.Clips.IsEmpty)];

    /// <summary>The row whose voice says where the pauses are; music on other rows does not cover them.</summary>
    public Track? SilenceTrack
    {
        get
        {
            var choices = VoiceChoices;
            return choices.FirstOrDefault(t => t.Id == _silenceTrack)
                ?? choices.FirstOrDefault(t => t.Id == _document.VoiceTrackId)
                ?? (choices.Count > 0 ? choices[0] : null);
        }
        set
        {
            if (value is not null && value.Id != SilenceTrack?.Id)
            {
                _silenceTrack = value.Id;
                OnPropertyChanged();
                FindSilences();
            }
        }
    }

    partial void OnShowsSilencesChanged(bool value) => FindSilences();

    partial void OnSilenceSensitivityChanged(double value)
    {
        OnPropertyChanged(nameof(SilenceSensitivityText));
        FindSilences();
    }

    partial void OnSilenceMinimumSecondsChanged(decimal? value) => FindSilences();

    /// <summary>Set by the window: saves a copy without the pauses next to the project and opens it.</summary>
    public Func<Task>? SummaryRequested { get; set; }

    [RelayCommand]
    private Task CreateSummary() => IsRecordingBusy || SummaryRequested is null ? Task.CompletedTask : SummaryRequested();

    /// <summary>The pauses with the current settings, once the voice has been listened to.</summary>
    public async Task<IReadOnlyList<TimeRange>> PausesAsync()
    {
        IReadOnlyList<TimeRange>? pauses;
        while ((pauses = PausesNow()) is null)
        {
            StatusMessage = Loc["Silence_Listening"];
            await EnvelopesReady.WaitAsync(_whileOpen);
        }

        StatusMessage = string.Empty;
        return pauses;
    }

    [RelayCommand]
    private void CloseSilences() => ShowsSilences = false;

    [RelayCommand]
    private void CutSilences()
    {
        var cuts = SilencePreview;
        if (cuts.Count == 0 || SilenceTrack is not { } voice || IsRecordingBusy)
        {
            return;
        }

        var playhead = TimelineEditor.AfterCuts(Playhead, cuts);
        ApplyEdit(TimelineEditor.CutRanges(_document, cuts, [voice.Id]), "Cmd_CutSilences");
        SeekTo(playhead);
        ShowsSilences = false;
        StatusMessage = Loc.Format("Silence_Cut", cuts.Count, ShortTime(Total(cuts)));
    }

    /// <summary>The pauses of the chosen row with the current settings; null while its files are being measured.</summary>
    private IReadOnlyList<TimeRange>? PausesNow()
    {
        if (SilenceTrack is not { } voice)
        {
            return [];
        }

        if (LevelsOf(voice) is not { } levels)
        {
            return null;
        }

        var found = Silences.Find(levels, SilenceSensitivity / 100, (double)(SilenceMinimumSeconds ?? 0.6m))
            .Select(p => new TimeRange(MediaTime.FromSeconds(p.Start), MediaTime.FromSeconds(p.End)))
            .ToList();
        return TimelineEditor.Merge(Rate, found);
    }

    /// <summary>The loudness of a row along the timeline, or null while it is measured (which this starts).</summary>
    private float[]? LevelsOf(Track track)
    {
        var index = Tracks.Where(t => t.Kind == TrackKind.Audio).ToList().IndexOf(track);
        var clips = AudioTimeline.From(_document).Tracks[index].Clips;
        Measure(clips.Select(c => c.Path));
        return LoudnessEnvelope.Along(clips, p => _envelopes.GetValueOrDefault(p), _document.Duration);
    }

    private void FindSilences()
    {
        if (!ShowsSilences)
        {
            SilencePreview = [];
            SilenceStatus = string.Empty;
            return;
        }

        var pauses = PausesNow();
        SilencePreview = pauses ?? [];
        SilenceStatus = SilenceTrack is null ? Loc["Silence_NoSound"]
            : pauses is null ? Loc["Silence_Listening"]
            : pauses.Count == 0 ? Loc["Silence_None"]
            : Loc.Format("Silence_Found", pauses.Count, ShortTime(Total(pauses)));
    }

    private void RefreshSilences()
    {
        if (!ShowsSilences)
        {
            return;
        }

        OnPropertyChanged(nameof(VoiceChoices));
        OnPropertyChanged(nameof(SilenceTrack));
        FindSilences();
    }

    private static MediaTime Total(IReadOnlyList<TimeRange> ranges) =>
        ranges.Aggregate(MediaTime.Zero, (sum, range) => sum + range.Length);

    private static string ShortTime(MediaTime time) => time.TotalSeconds < 60
        ? string.Create(Loc.Culture, $"{time.TotalSeconds:0.0} s")
        : $"{(int)time.TotalSeconds / 60}:{(int)time.TotalSeconds % 60:00} min";

    /// <summary>Measures, in the background, the files that have not been measured.</summary>
    private void Measure(IEnumerable<string> paths)
    {
        var missing = paths.Distinct().Where(p => !_envelopes.ContainsKey(p)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        foreach (var path in missing)
        {
            _envelopes[path] = null;
        }

        EnvelopesReady = Task.WhenAll([EnvelopesReady, .. missing.Select(MeasureLoudnessAsync)]);
    }

    private async Task MeasureLoudnessAsync(string path)
    {
        LoudnessEnvelope envelope;
        try
        {
            var backend = _services.Media.Backend;
            envelope = await _services.Media.Measurements.RunAsync(
                () => LoudnessEnvelope.Analyze(() => backend.OpenAudio(path), _whileOpen), _whileOpen);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A file that cannot be read is heard as silence, so it counts as silence.
            Log.Error($"Measuring the loudness of {path}", ex);
            envelope = new LoudnessEnvelope([]);
        }

        var shown = new TaskCompletionSource();
        PostToUi(() =>
        {
            _envelopes[path] = envelope;
            OnLoudnessMeasured();
            shown.SetResult();
        });
        await shown.Task.WaitAsync(_whileOpen);
    }

    private void OnLoudnessMeasured()
    {
        RefreshSilences();
        if (Tracks.Any(t => t.Ducks))
        {
            UpdateAudioTimeline();
            RaiseEnhancementProperties();
        }
    }
}
