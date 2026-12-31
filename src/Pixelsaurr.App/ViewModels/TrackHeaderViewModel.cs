using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Controls;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Controls of one row header of the timeline. Video tracks make no sound, so they only take up their height.</summary>
public sealed class TrackHeaderViewModel : ObservableObject, IDisposable
{
    private readonly VideoDocumentViewModel _owner;

    public TrackHeaderViewModel(VideoDocumentViewModel owner, Track track)
    {
        _owner = owner;
        Track = track;
        ImproveCommand = new RelayCommand(() => owner.ShowEnhancementCommand.Execute(track));
        track.PropertyChanged += OnTrackChanged;
    }

    public Track Track { get; }

    public IRelayCommand ImproveCommand { get; }

    public double Height => HasAudioControls ? TimelineCanvas.AudioTrackHeight : TimelineCanvas.VideoTrackHeight;

    public bool HasAudioControls => Track.Kind == TrackKind.Audio;

    public bool IsMuted
    {
        get => Track.IsMuted;
        set => _owner.SetTrackMuted(Track, value);
    }

    public bool IsSolo
    {
        get => Track.IsSolo;
        set => _owner.SetTrackSolo(Track, value);
    }

    public bool IsDucking
    {
        get => Track.Ducks;
        set => _owner.SetTrackDucking(Track, value);
    }

    public bool IsArmed
    {
        get => _owner.ArmedTrack == Track;
        set => _owner.SetArmed(Track, value);
    }

    public double VolumePercent
    {
        get => Math.Round(Track.Volume * 100);
        set => _owner.SetTrackVolume(Track, value);
    }

    public string VolumeText => $"{VolumePercent:0} %";

    public void RefreshArmed() => OnPropertyChanged(nameof(IsArmed));

    public void Dispose() => Track.PropertyChanged -= OnTrackChanged;

    private void OnTrackChanged(object? sender, PropertyChangedEventArgs e) => OnPropertyChanged(string.Empty);
}
