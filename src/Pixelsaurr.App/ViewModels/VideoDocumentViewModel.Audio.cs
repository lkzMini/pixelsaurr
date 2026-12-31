using System.Collections.ObjectModel;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Audio controls: mute, solo and volume of each track; volume and fades of the selected clip.</summary>
public sealed partial class VideoDocumentViewModel
{
    private const double MaxVolumePercent = 200;

    /// <summary>One per track, in the order the timeline draws the rows.</summary>
    public ObservableCollection<TrackHeaderViewModel> TrackHeaders { get; } = [];

    public AudioTimeline AudioTimeline => _audioClock.Timeline;

    /// <summary>The clip whose sound the selection refers to: a video clip stands for its linked audio.</summary>
    private Clip? AudioClipOfSelection => SelectedAudioClips() is [var only] ? only : null;

    public bool HasClipAudio => AudioClipOfSelection is not null;

    public bool ShowsClipProperties => _selectedClips.Count > 0 && !ShowsTitleProperties;

    public string ClipAudioHint => SelectedAudioClips().Count switch
    {
        0 => Loc["Clip_NoAudio"],
        1 => string.Empty,
        _ => Loc["Clip_SelectOne"],
    };

    public string ClipName => AudioClipOfSelection is { } clip ? _document.FindMedia(clip.MediaId)?.Name ?? string.Empty : string.Empty;

    public double ClipVolumePercent
    {
        get => Math.Round((AudioClipOfSelection?.Volume ?? 1) * 100);
        set
        {
            if (AudioClipOfSelection is { } clip && Math.Round(value) != Math.Round(clip.Volume * 100))
            {
                SetClipValue(clip.Id, "Volume", clip.Volume, ToGain(value), (c, v) => c with { Volume = v }, "Cmd_ClipVolume");
            }
        }
    }

    public string ClipVolumeText => $"{ClipVolumePercent:0} %";

    public decimal? ClipFadeInSeconds
    {
        get => AudioClipOfSelection is { } clip ? FadeSeconds(clip, clip.FadeIn) : null;
        set
        {
            if (AudioClipOfSelection is { } clip && value is { } seconds && seconds != FadeSeconds(clip, clip.FadeIn))
            {
                SetClipValue(clip.Id, "FadeIn", clip.FadeIn, ToFade(clip, seconds), (c, v) => c with { FadeIn = v }, "Cmd_ClipFadeIn");
            }
        }
    }

    public decimal? ClipFadeOutSeconds
    {
        get => AudioClipOfSelection is { } clip ? FadeSeconds(clip, clip.FadeOut) : null;
        set
        {
            if (AudioClipOfSelection is { } clip && value is { } seconds && seconds != FadeSeconds(clip, clip.FadeOut))
            {
                SetClipValue(clip.Id, "FadeOut", clip.FadeOut, ToFade(clip, seconds), (c, v) => c with { FadeOut = v }, "Cmd_ClipFadeOut");
            }
        }
    }

    public void SetTrackMuted(Track track, bool muted)
    {
        if (track.IsMuted != muted)
        {
            Execute(new ToggleCommand(value => ChangeTrack(() => track.IsMuted = value), muted, "Cmd_MuteTrack"));
        }
    }

    public void SetTrackSolo(Track track, bool solo)
    {
        if (track.IsSolo != solo)
        {
            Execute(new ToggleCommand(value => ChangeTrack(() => track.IsSolo = value), solo, "Cmd_SoloTrack"));
        }
    }

    public void SetTrackVolume(Track track, double percent)
    {
        if (Math.Round(percent) != Math.Round(track.Volume * 100))
        {
            Execute(new SetPropertyCommand<double>(
                track, nameof(Track.Volume), value => ChangeTrack(() => track.Volume = value), track.Volume, ToGain(percent), "Cmd_TrackVolume"));
        }
    }

    private static double ToGain(double percent) => Math.Clamp(Math.Round(percent), 0, MaxVolumePercent) / 100;

    private static decimal FadeSeconds(Clip clip, MediaTime fade) =>
        Math.Round((decimal)MediaTime.Min(fade, clip.Duration).Ticks / MediaTime.TicksPerSecond, 2);

    private static MediaTime ToFade(Clip clip, decimal seconds) =>
        MediaTime.Clamp(new MediaTime((long)(Math.Clamp(seconds, 0, 1_000_000) * MediaTime.TicksPerSecond)), MediaTime.Zero, clip.Duration);

    private List<Clip> SelectedAudioClips()
    {
        var clips = new List<Clip>();
        foreach (var id in _selectedClips)
        {
            if (_document.FindClip(id) is not { } found)
            {
                continue;
            }

            var target = found.Track.Kind == TrackKind.Audio ? found
                : found.Clip.LinkedClipId is { } partner ? _document.FindClip(partner) : null;
            if (target is { Track.Kind: TrackKind.Audio, Clip: var clip } && clips.All(c => c.Id != clip.Id))
            {
                clips.Add(clip);
            }
        }

        return clips;
    }

    private void ChangeTrack(Action change)
    {
        change();
        _document.RaiseTimelineChanged();
    }

    private void SetClipValue<T>(Guid clipId, string property, T oldValue, T newValue, Func<Clip, T, Clip> with, string description)
    {
        Execute(new SetPropertyCommand<T>(
            _document,
            $"{property}:{clipId}",
            value =>
            {
                if (_document.FindClip(clipId) is { } found)
                {
                    found.Track.Clips = found.Track.Clips.Replace(found.Clip, with(found.Clip, value));
                    _document.RaiseTimelineChanged();
                }
            },
            oldValue,
            newValue,
            description));
        OnClipPropertiesChanged();
    }

    private void OnClipPropertiesChanged()
    {
        OnPropertyChanged(nameof(ShowsClipProperties));
        OnPropertyChanged(nameof(ShowsSpeed));
        OnPropertyChanged(nameof(ShowsColor));
        OnPropertyChanged(nameof(HasColorChanges));
        OnPropertyChanged(nameof(ClipBrightness));
        OnPropertyChanged(nameof(ClipContrast));
        OnPropertyChanged(nameof(ClipSaturation));
        OnPropertyChanged(nameof(ClipWarmth));
        OnPropertyChanged(nameof(ClipBrightnessText));
        OnPropertyChanged(nameof(ClipContrastText));
        OnPropertyChanged(nameof(ClipSaturationText));
        OnPropertyChanged(nameof(ClipWarmthText));
        OnPropertyChanged(nameof(ClipSpeedPercent));
        OnPropertyChanged(nameof(HasClipAudio));
        OnPropertyChanged(nameof(ClipAudioHint));
        OnPropertyChanged(nameof(ClipName));
        OnPropertyChanged(nameof(ClipVolumePercent));
        OnPropertyChanged(nameof(ClipVolumeText));
        OnPropertyChanged(nameof(ClipFadeInSeconds));
        OnPropertyChanged(nameof(ClipFadeOutSeconds));
        RaiseTransitionProperties();
        RaiseTitleProperties();
        RaiseEnhancementProperties();
    }

    private void SyncTrackHeaders()
    {
        foreach (var header in TrackHeaders)
        {
            header.Dispose();
        }

        TrackHeaders.Clear();
        if (ArmedTrack is { } armed && !Tracks.Contains(armed))
        {
            SetArmed(armed, false);
        }

        foreach (var track in Tracks.Where(t => t.Kind == TrackKind.Video).Reverse().Concat(Tracks.Where(t => t.Kind == TrackKind.Audio)))
        {
            TrackHeaders.Add(new TrackHeaderViewModel(this, track));
        }
    }
}
