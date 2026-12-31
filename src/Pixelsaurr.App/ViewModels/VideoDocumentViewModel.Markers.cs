using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.ViewModels;

/// <summary>One marker in the list, with the name that can be typed.</summary>
public sealed class MarkerRow(VideoDocumentViewModel owner, Marker marker) : ObservableObject
{
    public Marker Marker { get; private set; } = marker;

    public void Show(Marker marker)
    {
        if (Marker != marker)
        {
            Marker = marker;
            OnPropertyChanged(nameof(Time));
            OnPropertyChanged(nameof(Name));
        }
    }

    public string Time => owner.Rate.Timecode(Marker.Time);

    public string Name
    {
        get => Marker.Name;
        set => owner.RenameMarker(Marker, value ?? string.Empty);
    }

    public IRelayCommand GoCommand => new RelayCommand(() => owner.SeekTo(Marker.Time));

    public IRelayCommand RemoveCommand => new RelayCommand(() => owner.RemoveMarker(Marker));
}

/// <summary>Markers on the timeline and freezing a frame.</summary>
public sealed partial class VideoDocumentViewModel
{
    private static readonly MediaTime FreezeLength = MediaTime.FromSeconds(2);

    private ImmutableArray<Marker> _listed;
    private IReadOnlyList<MarkerRow> _markerRows = [];

    /// <summary>The same rows until the markers change, so that the box being typed in stays.</summary>
    public IReadOnlyList<MarkerRow> MarkerRows
    {
        get
        {
            if (_listed != _document.Markers)
            {
                _listed = _document.Markers;
                if (_markerRows.Count == _listed.Length)
                {
                    for (var i = 0; i < _listed.Length; i++)
                    {
                        _markerRows[i].Show(_listed[i]);
                    }
                }
                else
                {
                    _markerRows = [.. _listed.Select(m => new MarkerRow(this, m))];
                }
            }

            return _markerRows;
        }
    }

    public bool HasMarkers => !_document.Markers.IsEmpty;

    /// <summary>Puts a marker at the playhead, or takes away the one that is there.</summary>
    [RelayCommand]
    private void ToggleMarker()
    {
        var there = _document.Markers.FirstOrDefault(m => m.Time == Playhead);
        SetMarkers(there is null
            ? [.. _document.Markers.Add(new Marker(Playhead, Loc.Format("Marker_Name", _document.Markers.Length + 1))).OrderBy(m => m.Time)]
            : _document.Markers.Remove(there), there is null ? "Cmd_AddMarker" : "Cmd_RemoveMarker");
    }

    public void RemoveMarker(Marker marker) => SetMarkers(_document.Markers.Remove(marker), "Cmd_RemoveMarker");

    public void RenameMarker(Marker marker, string name)
    {
        var index = _document.Markers.IndexOf(marker);
        if (index < 0 || marker.Name == name)
        {
            return;
        }

        SetMarkers(_document.Markers.SetItem(index, marker with { Name = name }), "Cmd_RenameMarker");
    }

    [RelayCommand]
    private void NextMarker() => GoToMarker(_document.Markers.FirstOrDefault(m => m.Time > Playhead));

    [RelayCommand]
    private void PreviousMarker() => GoToMarker(_document.Markers.LastOrDefault(m => m.Time < Playhead));

    private void GoToMarker(Marker? marker)
    {
        if (marker is not null)
        {
            SeekTo(marker.Time);
        }
    }

    private void SetMarkers(ImmutableArray<Marker> markers, string description) => Execute(new SetPropertyCommand<ImmutableArray<Marker>>(
        _document, nameof(VideoDocument.Markers) + description, value => _document.Markers = value, _document.Markers, markers, description));

    private void RaiseMarkers()
    {
        OnPropertyChanged(nameof(MarkerRows));
        OnPropertyChanged(nameof(HasMarkers));
    }

    [RelayCommand]
    private void FreezeFrame()
    {
        var edit = TimelineEditor.Freeze(_document, Playhead, FreezeLength);
        if (edit.IsEmpty)
        {
            TimelineNotice = Loc["Freeze_NoVideo"];
            return;
        }

        ApplyEdit(edit, "Cmd_FreezeFrame");
        _selectedClips.Clear();
        _selectedClips.UnionWith(edit.ResultingClipIds);
        SelectionChanged();
    }
}
