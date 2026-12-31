using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.ViewModels;

/// <summary>A place on a video track where a transition is, or can go: one edge of a clip.</summary>
public readonly record struct TransitionSpot(Guid ClipId, TransitionEdge Edge);

/// <summary>Adding, selecting, resizing and removing the transitions of the video tracks.</summary>
public sealed partial class VideoDocumentViewModel
{
    private TransitionSpot? _selectedTransition;
    private bool _limited;

    /// <summary>A short explanation that replaces the next-step hint until the selection changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NextStep))]
    public partial string TimelineNotice { get; set; } = string.Empty;

    public TransitionSpot? SelectedTransition => _selectedTransition;

    public bool ShowsTransitionProperties => Applied is not null;

    public bool ShowsNoProperties => !ShowsClipProperties && !ShowsTitleProperties && !ShowsTransitionProperties && !ShowsEnhancement;

    private AppliedTransition? Applied => _selectedTransition is { } spot ? AppliedAt(spot) : null;

    private AppliedTransition? AppliedAt(TransitionSpot spot) =>
        _document.FindClip(spot.ClipId) is { } found
            ? Transitions.On(found.Track, Rate).FirstOrDefault(t => t.ClipId == spot.ClipId && t.Edge == spot.Edge)
            : null;

    public IReadOnlyList<Choice<TransitionKind>> TransitionKinds { get; } =
        Enum.GetValues<TransitionKind>().Select(k => new Choice<TransitionKind>(k, Loc["Transition_" + k])).ToList();

    public Choice<TransitionKind>? SelectedTransitionKind
    {
        get => Applied is { } applied ? TransitionKinds.First(c => c.Value == applied.Kind) : null;
        set
        {
            if (value is not null && Applied is { } applied && value.Value != applied.Kind)
            {
                PlaceTransition(value.Value, new TransitionSpot(applied.ClipId, applied.Edge), applied.Requested);
            }
        }
    }

    public decimal? TransitionSeconds
    {
        get => Applied is { } applied ? Math.Round((decimal)applied.Duration.TotalSeconds, 2) : null;
        set
        {
            if (value is { } seconds && Applied is { } applied && seconds != TransitionSeconds)
            {
                PlaceTransition(applied.Kind, new TransitionSpot(applied.ClipId, applied.Edge), MediaTime.FromSeconds((double)Math.Max(0, seconds)));
            }
        }
    }

    public string TransitionPlace => Applied switch
    {
        { IsCut: true } => Loc["Transition_AtCut"],
        { Edge: TransitionEdge.In } => Loc["Transition_AtStart"],
        { } => Loc["Transition_AtEnd"],
        _ => string.Empty,
    };

    /// <summary>Why it is shorter than asked, or why a picture stays still; empty when there is nothing to explain.</summary>
    public string TransitionNote
    {
        get
        {
            if (Applied is not { } applied)
            {
                return string.Empty;
            }

            var notes = new List<string>();
            if (_limited || applied.Duration < Rate.SnapToFrame(applied.Requested))
            {
                notes.Add(Loc.Format("Transition_Limited", Seconds(applied.MaxDuration)));
            }

            if (HoldsStillPicture(applied))
            {
                notes.Add(Loc["Transition_Still"]);
            }

            return string.Join("\n\n", notes);
        }
    }

    private static string Seconds(MediaTime time) => time.TotalSeconds.ToString("0.##", Loc.Culture);

    /// <summary>A dissolve shows both clips at once; a file with nothing recorded beyond the cut holds its last or first picture.</summary>
    private bool HoldsStillPicture(AppliedTransition applied)
    {
        if (applied.Kind != TransitionKind.CrossDissolve || applied.Outgoing is not { } from || applied.Incoming is not { } to)
        {
            return false;
        }

        var after = _document.FindMedia(from.MediaId)?.SourceLength;
        var shortAfter = after is { } length && length - from.SourceOut < (applied.End - applied.Cut).Scaled(from.Speed);
        var shortBefore = _document.FindMedia(to.MediaId)?.SourceLength is not null && to.SourceIn < (applied.Cut - applied.Start).Scaled(to.Speed);
        return shortAfter || shortBefore;
    }

    public void SelectTransition(TransitionSpot spot)
    {
        if (_selectedTransition == spot)
        {
            return;
        }

        _selectedClips.Clear();
        _selectedTransition = spot;
        _limited = false;
        SelectionChanged();
    }

    private void RaiseTransitionProperties()
    {
        OnPropertyChanged(nameof(SelectedTransition));
        OnPropertyChanged(nameof(ShowsTransitionProperties));
        OnPropertyChanged(nameof(ShowsNoProperties));
        OnPropertyChanged(nameof(ShowsSoundPanels));
        OnPropertyChanged(nameof(SelectedTransitionKind));
        OnPropertyChanged(nameof(TransitionSeconds));
        OnPropertyChanged(nameof(TransitionPlace));
        OnPropertyChanged(nameof(TransitionNote));
    }

    /// <summary>Forgets the selected transition when clips are selected or it no longer exists.</summary>
    private void PruneTransition()
    {
        if (_selectedTransition is { } spot && (_selectedClips.Count > 0 || AppliedAt(spot) is null))
        {
            _selectedTransition = null;
            _limited = false;
        }
    }

    /// <summary>Whether a transition of this kind can go on that edge; a cross dissolve only on a cut.</summary>
    public bool CanPlaceTransition(TransitionKind kind, TransitionSpot spot) =>
        _document.FindClip(spot.ClipId) is { Track: { Kind: TrackKind.Video } track }
        && Transitions.MaxDuration(track, spot.ClipId, spot.Edge, kind, Rate) > MediaTime.Zero;

    /// <summary>Puts a transition on an edge (with the duration it had, or the default) and selects it.</summary>
    public void PlaceTransition(TransitionKind kind, TransitionSpot spot, MediaTime? duration = null)
    {
        if (_document.FindClip(spot.ClipId) is not { Track: { Kind: TrackKind.Video } track })
        {
            TimelineNotice = Loc["Transition_NoPlace"];
            return;
        }

        if (!CanPlaceTransition(kind, spot))
        {
            TimelineNotice = Loc[kind == TransitionKind.CrossDissolve ? "Transition_NeedsCut" : "Transition_NoRoom"];
            return;
        }

        var (clipId, edge) = Transitions.Owner(track, spot.ClipId, spot.Edge);
        var owner = new TransitionSpot(clipId, edge);
        var asked = Rate.SnapToFrame(duration ?? AppliedAt(owner)?.Requested ?? Transitions.DefaultDuration);
        ApplyEdit(Transitions.Set(_document, clipId, edge, new Transition(kind, asked)), "Cmd_Transition");
        _selectedClips.Clear();
        _selectedTransition = owner;
        _limited = AppliedAt(owner) is { } applied && applied.Duration < asked;
        TimelineNotice = string.Empty;
        SelectionChanged();
    }

    /// <summary>
    /// The toolbar buttons: changes the selected transition, or adds one on the edge nearest the playhead (of the selected
    /// clips, when there are some).
    /// </summary>
    [RelayCommand]
    private void AddTransition(TransitionKind kind)
    {
        if (Applied is { } applied)
        {
            PlaceTransition(kind, new TransitionSpot(applied.ClipId, applied.Edge));
            return;
        }

        var spot = _document.Tracks
            .Where(t => t.Kind == TrackKind.Video)
            .SelectMany(t => t.Clips)
            .Where(c => _selectedClips.Count == 0 || !_selectedClips.Any(IsOnVideo) || _selectedClips.Contains(c.Id))
            .SelectMany(c => new[] { (Spot: new TransitionSpot(c.Id, TransitionEdge.In), Time: c.Start), (Spot: new TransitionSpot(c.Id, TransitionEdge.Out), Time: c.End) })
            .Where(e => CanPlaceTransition(kind, e.Spot))
            .OrderBy(e => Math.Abs((e.Time - Playhead).Ticks))
            .Select(e => (TransitionSpot?)e.Spot)
            .FirstOrDefault();

        if (spot is { } found)
        {
            PlaceTransition(kind, found);
        }
        else
        {
            TimelineNotice = Loc[kind == TransitionKind.CrossDissolve ? "Transition_NeedsCut" : "Transition_NoPlace"];
        }
    }

    private bool IsOnVideo(Guid clipId) => _document.FindClip(clipId) is { Track.Kind: TrackKind.Video };

    /// <summary>Computes (without applying) the duration that follows one edge of the block being dragged.</summary>
    public TimelineEdit PlanTransitionDuration(TransitionSpot spot, MediaTime edgeTime)
    {
        if (AppliedAt(spot) is not { } applied)
        {
            return new TimelineEdit([]);
        }

        // A cut's block grows on both sides at once.
        var reach = new MediaTime(Math.Abs((edgeTime - applied.Cut).Ticks));
        var duration = MediaTime.Max(applied.IsCut ? reach * 2 : reach, Rate.FrameDuration);
        return Transitions.Set(_document, spot.ClipId, spot.Edge, new Transition(applied.Kind, duration));
    }

    [RelayCommand]
    private void RemoveTransition()
    {
        if (_selectedTransition is not { } spot)
        {
            return;
        }

        ApplyEdit(Transitions.Set(_document, spot.ClipId, spot.Edge, null), "Cmd_RemoveTransition");
        _selectedTransition = null;
        SelectionChanged();
    }
}
