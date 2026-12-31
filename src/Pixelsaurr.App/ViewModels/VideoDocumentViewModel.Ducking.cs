using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Music that goes down on its own while there is a voice.</summary>
public sealed partial class VideoDocumentViewModel
{
    public bool DucksUnderVoice
    {
        get => EnhanceTrack?.Ducks ?? false;
        set
        {
            if (EnhanceTrack is { } track)
            {
                SetTrackDucking(track, value);
            }
        }
    }

    public double DuckDecibels
    {
        get => Math.Round(EnhanceTrack?.DuckDecibels ?? Track.DefaultDuckDecibels);
        set
        {
            var decibels = Math.Clamp(Math.Round(value), Track.MinDuckDecibels, Track.MaxDuckDecibels);
            if (EnhanceTrack is { } track && decibels != DuckDecibels)
            {
                Execute(new SetPropertyCommand<double>(
                    track, nameof(Track.DuckDecibels), v => ChangeTrack(() => track.DuckDecibels = v), track.DuckDecibels, decibels, "Cmd_DuckMusic"));
            }
        }
    }

    public string DuckText => Loc.Format("Duck_Value", DuckDecibels);

    /// <summary>Why the music of this row would not go down anywhere.</summary>
    public string DuckNote => EnhanceTrack is { Ducks: true }
        && !Tracks.Any(t => t.Kind == TrackKind.Audio && !t.Ducks && !t.Clips.IsEmpty) ? Loc["Duck_NoVoice"] : string.Empty;

    public void SetTrackDucking(Track track, bool ducks)
    {
        ArgumentNullException.ThrowIfNull(track);
        if (track.Ducks != ducks)
        {
            Execute(new ToggleCommand(value => ChangeTrack(() => track.Ducks = value), ducks, "Cmd_DuckMusic"));
        }
    }

    /// <summary>Picks the music row (the selected one, or one that is not the voice) and lets it go down under the voice.</summary>
    [RelayCommand]
    private void LowerMusic()
    {
        var voice = Tracks.FirstOrDefault(t => t.Id == _document.VoiceTrackId) ?? Tracks.FirstOrDefault(t => t.Kind == TrackKind.Audio && !t.Clips.IsEmpty);
        var music = EnhanceTrack is { } chosen && chosen != voice ? chosen
            : Tracks.LastOrDefault(t => t.Kind == TrackKind.Audio && t != voice && !t.Clips.IsEmpty);
        if (music is null)
        {
            TimelineNotice = Loc["Duck_NoMusic"];
            return;
        }

        SetTrackDucking(music, true);
        ClearSelection();
        _askedTrack = music.Id;
        RaiseEnhancementProperties();
    }

    /// <summary>The files of the voice rows have to be measured before any music can go down.</summary>
    private void MeasureVoices()
    {
        if (Tracks.Any(t => t.Ducks))
        {
            Measure(Tracks.Where(t => t.Kind == TrackKind.Audio && !t.Ducks).SelectMany(PathsOf));
        }
    }
}
