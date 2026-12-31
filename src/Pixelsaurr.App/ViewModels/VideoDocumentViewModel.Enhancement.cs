using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio.Enhancement;

namespace Pixelsaurr.App.ViewModels;

/// <summary>A ready-made tone: bass, middle and treble in decibels.</summary>
public sealed record TonePreset(string Label, double Bass, double Mid, double Treble);

/// <summary>"Improve voice" and each of its effects, for the audio track of the selected clip or the one asked for.</summary>
public sealed partial class VideoDocumentViewModel
{
    private readonly Dictionary<string, AudioProfile?> _profiles = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unreadable = new(StringComparer.Ordinal);
    private IReadOnlyList<TonePreset>? _tonePresets;
    private Guid? _askedTrack;
    private bool _hearOriginal;
    private int _toggleCount;

    /// <summary>Completes when the files of the improved tracks have been measured.</summary>
    public Task ProfilesReady { get; private set; } = Task.CompletedTask;

    public IReadOnlyList<TonePreset> TonePresets => _tonePresets ??=
    [
        new(Loc["Tone_Natural"], 0, 0, 0),
        new(Loc["Tone_Clear"], -4, 1, 4),
        new(Loc["Tone_Warm"], 3, 0, -1),
        new(Loc["Tone_Bright"], -2, 2, 6),
    ];

    /// <summary>The audio track the sound panel is about, or null when it is not shown.</summary>
    public Track? EnhanceTrack
    {
        get
        {
            if (AudioClipOfSelection is { } clip)
            {
                return _document.FindClip(clip.Id)?.Track;
            }

            return _selectedClips.Count == 0 && !ShowsTransitionProperties
                ? Tracks.FirstOrDefault(t => t.Id == _askedTrack && t.Kind == TrackKind.Audio)
                : null;
        }
    }

    public bool ShowsEnhancement => EnhanceTrack is not null;

    /// <summary>The inspector holds the selected clip's properties, the sound panel or both.</summary>
    public bool ShowsSoundPanels => !ShowsTransitionProperties && (ShowsClipProperties || ShowsEnhancement);

    private AudioEnhancement Enhancement => EnhanceTrack?.Enhancement ?? AudioEnhancement.Off;

    public string EnhanceTitle => EnhanceTrack is { } track ? Loc.Format("Enhance_Title", track.Name) : string.Empty;

    public bool IsImproved => Enhancement.IsActive;

    public bool ReducesNoise
    {
        get => Enhancement.ReducesNoise;
        set => Switch(e => e with { ReducesNoise = value }, value != Enhancement.ReducesNoise);
    }

    public double NoisePercent
    {
        get => Math.Round(Enhancement.NoiseAmount * 100);
        set => Adjust("Noise", e => e with { NoiseAmount = value / 100 }, Math.Round(value) != NoisePercent);
    }

    public bool Equalizes
    {
        get => Enhancement.Equalizes;
        set => Switch(e => e with { Equalizes = value }, value != Enhancement.Equalizes);
    }

    public double Bass
    {
        get => Math.Round(Enhancement.Bass);
        set => Adjust("Bass", e => e with { Bass = Math.Round(value) }, Math.Round(value) != Bass);
    }

    public double Mid
    {
        get => Math.Round(Enhancement.Mid);
        set => Adjust("Mid", e => e with { Mid = Math.Round(value) }, Math.Round(value) != Mid);
    }

    public double Treble
    {
        get => Math.Round(Enhancement.Treble);
        set => Adjust("Treble", e => e with { Treble = Math.Round(value) }, Math.Round(value) != Treble);
    }

    /// <summary>The preset the three controls match, or null when they were set by hand.</summary>
    public TonePreset? SelectedTonePreset
    {
        get => TonePresets.FirstOrDefault(p => p.Bass == Bass && p.Mid == Mid && p.Treble == Treble);
        set
        {
            if (value is not null && value != SelectedTonePreset)
            {
                Switch(e => e with { Equalizes = true, Bass = value.Bass, Mid = value.Mid, Treble = value.Treble }, true);
            }
        }
    }

    public bool Compresses
    {
        get => Enhancement.Compresses;
        set => Switch(e => e with { Compresses = value }, value != Enhancement.Compresses);
    }

    public double CompressionPercent
    {
        get => Math.Round(Enhancement.CompressionAmount * 100);
        set => Adjust("Compression", e => e with { CompressionAmount = value / 100 }, Math.Round(value) != CompressionPercent);
    }

    public bool Normalizes
    {
        get => Enhancement.Normalizes;
        set => Switch(e => e with { Normalizes = value }, value != Enhancement.Normalizes);
    }

    public double TargetDecibels
    {
        get => Math.Round(Enhancement.TargetDecibels);
        set => Adjust("Target", e => e with { TargetDecibels = Math.Round(value) }, Math.Round(value) != TargetDecibels);
    }

    /// <summary>Plays this track without its effects to compare; not part of the project.</summary>
    public bool HearOriginal
    {
        get => _hearOriginal;
        set
        {
            if (SetProperty(ref _hearOriginal, value))
            {
                UpdateAudioTimeline();
                RaiseEnhancementProperties();
                RaiseSoundDrawing();
            }
        }
    }

    /// <summary>What is going on with the effects, when there is something to say.</summary>
    public string EnhanceStatus
    {
        get
        {
            if (EnhanceTrack is not { } track || !track.Enhancement.IsActive)
            {
                return string.Empty;
            }

            if (PathsOf(track).Any(_unreadable.Contains))
            {
                return Loc["Enhance_Unreadable"];
            }

            if (PathsOf(track).Any(p => _profiles.GetValueOrDefault(p) is null))
            {
                return Loc["Enhance_Analyzing"];
            }

            // Reasons why none of the effects would be heard.
            var index = Tracks.Where(t => t.Kind == TrackKind.Audio).ToList().IndexOf(track);
            var audible = index >= 0 && index < AudioTimeline.Tracks.Count && AudioTimeline.Tracks[index].IsAudible && track.Volume > 0;
            return !audible ? Loc["Enhance_RowSilent"] : HearOriginal ? Loc["Enhance_HearingOriginal"] : string.Empty;
        }
    }

    public string NoiseValueText => Loc.Format("Enhance_NoiseValue", NoisePercent, Math.Round(NoiseReducer.MaxReductionDecibels(Enhancement.NoiseAmount)));

    public string BassText => Decibels(Bass);

    public string MidText => Decibels(Mid);

    public string TrebleText => Decibels(Treble);

    public string CompressionValueText =>
        Loc.Format("Enhance_CompressValue", CompressionPercent, (1 + 3 * Enhancement.CompressionAmount).ToString("0.#", Loc.Culture));

    public string TargetText => Decibels(TargetDecibels);

    /// <summary>Why noise reduction would change little or nothing with this sound.</summary>
    public string NoiseNote => Note(ReducesNoise, profile =>
        NoisePercent <= 0 ? null
        : !profile.HasNoise ? "Enhance_NoQuietMoment"
        : profile.NoiseDecibels < -65 ? "Enhance_HardlyAnyNoise" : null);

    public string ToneNote => Equalizes && Bass == 0 && Mid == 0 && Treble == 0 ? Loc["Enhance_ToneFlat"] : string.Empty;

    public string CompressionNote => Compresses && CompressionPercent <= 0
        ? Loc["Enhance_AtZero"]
        : Note(Compresses, profile => profile.SpreadDecibels < 4 ? "Enhance_AlreadyEven" : null);

    public string LoudnessNote => Note(Normalizes, profile =>
        Math.Abs(TargetDecibels - profile.SpeechDecibels) < 1 ? "Enhance_AlreadyThere"
        : TargetDecibels - profile.SpeechDecibels > 30 ? "Enhance_TooQuiet" : null);

    private static string Decibels(double value) => string.Create(Loc.Culture, $"{value:+0;−0;0} dB");

    /// <summary>The note about the first file of the row that has one.</summary>
    private string Note(bool isOn, Func<AudioProfile, string?> about)
    {
        if (!isOn || EnhanceTrack is not { } track)
        {
            return string.Empty;
        }

        var key = PathsOf(track).Select(p => _profiles.GetValueOrDefault(p)).OfType<AudioProfile>().Select(about).FirstOrDefault(k => k is not null);
        return key is null ? string.Empty : Loc[key];
    }

    /// <summary>Opens the sound panel of a track (of the voice track when none is given).</summary>
    [RelayCommand]
    private void ShowEnhancement(Track? track)
    {
        // Asked in general while a clip's sound is already on screen: leave it.
        if (track is null && ShowsEnhancement)
        {
            return;
        }

        track ??= Tracks.FirstOrDefault(t => t.Id == _document.VoiceTrackId) ?? Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && !t.Clips.IsEmpty);
        if (track is null || track.Clips.IsEmpty)
        {
            TimelineNotice = Loc["Enhance_NothingYet"];
            return;
        }

        ClearSelection();
        _askedTrack = track.Id;
        RaiseEnhancementProperties();
    }

    [RelayCommand]
    private void ImproveVoice() => Switch(_ => AudioEnhancement.Voice, Enhancement != AudioEnhancement.Voice);

    [RelayCommand]
    private void RemoveImprovements() => Switch(_ => AudioEnhancement.Off, Enhancement != AudioEnhancement.Off);

    /// <summary>A switch or a button: its own undo step.</summary>
    private void Switch(Func<AudioEnhancement, AudioEnhancement> change, bool differs) =>
        ChangeEnhancement($"Switch{_toggleCount++}", change, differs);

    /// <summary>A slider: the steps of one drag merge into one.</summary>
    private void Adjust(string control, Func<AudioEnhancement, AudioEnhancement> change, bool differs) =>
        ChangeEnhancement(control, change, differs);

    private void ChangeEnhancement(string key, Func<AudioEnhancement, AudioEnhancement> change, bool differs)
    {
        if (!differs || EnhanceTrack is not { } track)
        {
            return;
        }

        HearOriginal = false;
        Execute(new SetPropertyCommand<AudioEnhancement>(
            track,
            $"Enhancement.{key}",
            value => ChangeTrack(() => track.Enhancement = value),
            track.Enhancement,
            change(track.Enhancement).Clamped(),
            "Cmd_ImproveSound"));
    }

    private void RaiseEnhancementProperties()
    {
        foreach (var name in new[]
        {
            nameof(EnhanceTrack), nameof(ShowsEnhancement), nameof(EnhanceTitle), nameof(IsImproved), nameof(ReducesNoise),
            nameof(NoisePercent), nameof(Equalizes), nameof(Bass), nameof(Mid), nameof(Treble), nameof(SelectedTonePreset),
            nameof(Compresses), nameof(CompressionPercent), nameof(Normalizes), nameof(TargetDecibels), nameof(EnhanceStatus),
            nameof(ShowsNoProperties), nameof(ShowsSoundPanels), nameof(NoiseValueText), nameof(BassText), nameof(MidText),
            nameof(TrebleText), nameof(CompressionValueText), nameof(TargetText), nameof(NoiseNote), nameof(ToneNote),
            nameof(CompressionNote), nameof(LoudnessNote), nameof(DucksUnderVoice), nameof(DuckDecibels), nameof(DuckText), nameof(DuckNote),
        })
        {
            OnPropertyChanged(name);
        }
    }

    private IEnumerable<string> PathsOf(Track track) =>
        track.Clips.Select(c => _document.FindMedia(c.MediaId)).OfType<MediaReference>().Where(IsThere).Select(m => m.Path).Distinct();

    /// <summary>Measures, in the background, the files the effects need and have not been measured.</summary>
    private void MeasureImprovedFiles()
    {
        var missing = Tracks.Where(t => t.Kind == TrackKind.Audio && t.Enhancement.IsActive)
            .SelectMany(PathsOf)
            .Where(p => !_profiles.ContainsKey(p))
            .ToList();
        if (missing.Count == 0)
        {
            return;
        }

        foreach (var path in missing)
        {
            _profiles[path] = null;
        }

        ProfilesReady = Task.WhenAll([ProfilesReady, .. missing.Select(MeasureAsync)]);
    }

    private async Task MeasureAsync(string path)
    {
        try
        {
            var backend = _services.Media.Backend;
            var profile = await _services.Media.Measurements.RunAsync(() => AudioProfile.Analyze(() => backend.OpenAudio(path), _whileOpen), _whileOpen);
            PostToUi(() =>
            {
                _profiles[path] = profile;
                UpdateAudioTimeline();
                RaiseEnhancementProperties();
                RaiseSoundDrawing();
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error($"Measuring the sound of {path}", ex);
            PostToUi(() =>
            {
                _unreadable.Add(path);
                RaiseEnhancementProperties();
            });
        }
    }
}
