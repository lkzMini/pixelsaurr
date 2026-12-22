using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Library;
using Pixelsaurr.Media.Playback;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Timeline editing: selection, move, trim, split, delete, separate audio, zoom and clip thumbnails.</summary>
public sealed partial class VideoDocumentViewModel
{
    private const double SnapPixels = 8;

    private readonly HashSet<Guid> _selectedClips = [];
    private readonly Dictionary<Guid, Filmstrip?> _filmstrips = [];
    private readonly Dictionary<Guid, Waveform?> _waveforms = [];

    /// <summary>Width in pixels of the timeline's track area, set by the control so "fit" and zoom buttons know it.</summary>
    public double TimelineWidth
    {
        get => Viewport.Width;
        set => Viewport.SetHorizontalExtent(_document.Duration, value);
    }

    public IReadOnlyCollection<Guid> SelectedClips => _selectedClips;

    /// <summary>Something to delete: clips or a transition.</summary>
    public bool HasSelection => _selectedClips.Count > 0 || _selectedTransition is not null;

    /// <summary>The thumbnails of a video, or null while they are being made or when there is nothing to show. Starts making them on first call.</summary>
    public Filmstrip? FilmstripOf(MediaReference media)
    {
        if (_filmstrips.TryGetValue(media.Id, out var ready))
        {
            return ready;
        }

        if (media.Kind != MediaKind.Video || !IsThere(media) || media.Properties is null)
        {
            return null;
        }

        _filmstrips[media.Id] = null;
        _ = BuildFilmstripAsync(media);
        return null;
    }

    private async Task BuildFilmstripAsync(MediaReference media)
    {
        try
        {
            var builder = _services.Media.CreateFilmstripBuilder();
            var (path, duration) = (media.Path, media.Properties!.Duration);
            var strip = await _services.Media.Drawings.RunAsync(() => builder.Build(path, duration, _whileOpen), _whileOpen);
            if (strip is null || _closed || !string.Equals(media.Path, path, StringComparison.Ordinal))
            {
                return;
            }

            _filmstrips[media.Id] = strip;
            TimelineChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is MediaException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"Filmstrip of {media.Path}", ex);
        }
    }

    /// <summary>The waveform of a media file, or null while it is being built or when there is nothing to show. Starts building it on first call.</summary>
    public Waveform? WaveformOf(MediaReference media)
    {
        if (_waveforms.TryGetValue(media.Id, out var ready))
        {
            return ready;
        }

        if (!media.HasAudio || !IsThere(media) || media.Properties is null)
        {
            return null;
        }

        _waveforms[media.Id] = null;
        _ = BuildWaveformAsync(media, media.Path, media.Properties.Duration);
        return null;
    }

    private async Task BuildWaveformAsync(MediaReference media, string path, MediaTime duration)
    {
        try
        {
            var builder = _services.Media.CreateWaveformBuilder();
            var waveform = await _services.Media.Drawings.RunAsync(() => builder.Build(path, duration, _whileOpen), _whileOpen);
            if (waveform is null || _closed || !string.Equals(media.Path, path, StringComparison.Ordinal))
            {
                return;
            }

            _waveforms[media.Id] = waveform;
            RaiseSoundDrawing();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is MediaException or IOException or UnauthorizedAccessException)
        {
            Log.Error($"Waveform of {path}", ex);
        }
    }

    private void OnMediaPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MediaReference media && e.PropertyName == nameof(MediaReference.Path))
        {
            _filmstrips.Remove(media.Id);
            _waveforms.Remove(media.Id);
            UpdateAudioTimeline();
            _player.SetTimeline(PreviewTimeline.From(_document));
            RaiseSoundDrawing();
        }
    }

    public void SelectClip(Guid id, bool additive)
    {
        if (additive)
        {
            if (!_selectedClips.Remove(id))
            {
                _selectedClips.Add(id);
            }
        }
        else if (!_selectedClips.Contains(id))
        {
            _selectedClips.Clear();
            _selectedClips.Add(id);
        }

        _selectedTransition = null;

        SelectionChanged();
    }

    /// <summary>A plain click on one of several selected clips narrows the selection to it.</summary>
    public void ClearSelectionExcept(Guid keep)
    {
        if (_selectedClips.RemoveWhere(id => id != keep) > 0)
        {
            SelectionChanged();
        }
    }

    public void ClearSelection()
    {
        if (!HasSelection)
        {
            return;
        }

        _selectedClips.Clear();
        _selectedTransition = null;
        SelectionChanged();
    }

    private void SelectionChanged()
    {
        PruneTransition();
        TimelineNotice = string.Empty;
        _askedTrack = null;
        HearOriginal = false;
        OnPropertyChanged(nameof(HasSelection));
        OnClipPropertiesChanged();
        TimelineChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PruneSelection()
    {
        var existing = _document.Tracks.SelectMany(t => t.Clips).Select(c => c.Id).ToHashSet();
        if (_selectedClips.RemoveWhere(id => !existing.Contains(id)) > 0)
        {
            OnPropertyChanged(nameof(HasSelection));
        }

        PruneTransition();
    }

    /// <summary>Computes (without applying) a move of the selected clips by <paramref name="rawDelta"/>, snapped to clip edges, the playhead and 0.</summary>
    public (TimelineEdit Edit, MediaTime Applied) PlanMove(MediaTime rawDelta, Guid primary, Track? targetTrack)
    {
        var moving = LinkedSelection();
        var clips = moving.Select(id => _document.FindClip(id)!.Value.Clip).ToList();
        var points = TimelineEditor.SnapPoints(_document, Playhead, moving);
        var threshold = Viewport.SpanOf(SnapPixels);
        var edges = clips.SelectMany(c => new[] { c.Start + rawDelta, c.End + rawDelta });
        var snapped = rawDelta + TimelineEditor.SnapOffset(edges, points, threshold);
        return TimelineEditor.Move(_document, moving, snapped, primary, targetTrack);
    }

    /// <summary>Computes a trim of one clip edge to <paramref name="rawTime"/>, snapped like a move.</summary>
    public TimelineEdit PlanTrim(Guid clipId, TrimEdge edge, MediaTime rawTime)
    {
        var points = TimelineEditor.SnapPoints(_document, Playhead, [clipId]);
        var snapped = rawTime + TimelineEditor.SnapOffset([rawTime], points, Viewport.SpanOf(SnapPixels));
        return TimelineEditor.Trim(_document, clipId, edge, snapped);
    }

    public void ApplyEdit(TimelineEdit edit, string description)
    {
        if (edit.IsEmpty)
        {
            return;
        }

        Execute(new TimelineEditCommand(_document, edit, description));
        StatusMessage = string.Empty;
        SeekTo(Playhead);
    }

    private HashSet<Guid> LinkedSelection()
    {
        var set = new HashSet<Guid>(_selectedClips);
        foreach (var id in _selectedClips)
        {
            if (_document.FindClip(id)?.Clip.LinkedClipId is { } partner)
            {
                set.Add(partner);
            }
        }

        return set;
    }

    [RelayCommand]
    private void SplitAtPlayhead()
    {
        var edit = TimelineEditor.Split(_document, Playhead, _selectedClips.Count > 0 ? _selectedClips : null);
        if (edit.IsEmpty)
        {
            StatusMessage = Loc["Timeline_NothingToSplit"];
            return;
        }

        ApplyEdit(edit, "Cmd_SplitClip");
    }

    [RelayCommand]
    private void DeleteSelected() => Delete(ripple: false);

    [RelayCommand]
    private void RippleDeleteSelected() => Delete(ripple: true);

    private void Delete(bool ripple)
    {
        if (_selectedTransition is not null)
        {
            RemoveTransition();
            return;
        }

        if (_selectedClips.Count == 0)
        {
            return;
        }

        ApplyEdit(TimelineEditor.Delete(_document, _selectedClips, ripple), ripple ? "Cmd_RippleDelete" : "Cmd_DeleteClips");
        _selectedClips.Clear();
        SelectionChanged();
    }

    [RelayCommand]
    private void SeparateAudio()
    {
        var edit = TimelineEditor.SeparateAudio(_document, _selectedClips);
        if (edit.IsEmpty)
        {
            StatusMessage = Loc["Timeline_NoLinkedAudio"];
            return;
        }

        ApplyEdit(edit, "Cmd_SeparateAudio");
    }

    [RelayCommand]
    private void ZoomIn() => Viewport.ZoomAround(TimelineViewport.ZoomStep, Playhead);

    [RelayCommand]
    private void ZoomOut() => Viewport.ZoomAround(1 / TimelineViewport.ZoomStep, Playhead);

    [RelayCommand]
    private void FitTimeline() => Viewport.Fit();
}
