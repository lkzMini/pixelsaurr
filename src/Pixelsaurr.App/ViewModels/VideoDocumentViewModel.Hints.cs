using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.App.ViewModels;

public sealed partial class VideoDocumentViewModel
{
    public bool HasDistortion => DistortionWarning.Length > 0;

    public bool IsTimelineEmpty => _document.Tracks.All(t => t.Clips.IsEmpty);

    /// <summary>One line above the timeline saying what to do next.</summary>
    public string NextStep => RecordingState == RecordingState.Idle && TimelineNotice.Length > 0 ? TimelineNotice
        : RecordingState == RecordingState.Idle && DistortionWarning is { Length: > 0 } warning ? warning
        : Loc[RecordingState switch
    {
        RecordingState.Countdown => "Next_Countdown",
        RecordingState.Recording => "Next_Recording",
        _ when IsTimelineEmpty && !HasMedia => "Next_Import",
        _ when IsTimelineEmpty => "Next_AddClip",
        _ when ShowsTransitionProperties => "Next_Transition",
        _ when ShowsTitleProperties => "Next_Title",
        _ when HasSelection => "Next_Clip",
        _ when ShowsEnhancement => IsImproved ? "Next_Compare" : "Next_Improve",
        _ when HasCut => "Next_Cut",
        _ => "Next_Play",
    }];

    private bool HasCut => _document.Tracks.Any(t => t.Kind == TrackKind.Video
        && t.Clips.Zip(t.Clips.Skip(1)).Any(p => p.First.Title is null && p.Second.Title is null && p.First.End == p.Second.Start && p.Second.TransitionIn is null));

    private void InitializeHints()
    {
        _document.TimelineChanged += (_, _) => RaiseHints();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HasSelection) or nameof(ShowsTitleProperties) or nameof(ShowsTransitionProperties)
                or nameof(HasMedia) or nameof(RecordingState) or nameof(ShowsEnhancement) or nameof(IsImproved))
            {
                RaiseHints();
            }
        };
    }

    private void RaiseHints()
    {
        _distortionWarning = null;
        OnPropertyChanged(nameof(IsTimelineEmpty));
        OnPropertyChanged(nameof(NextStep));
        OnPropertyChanged(nameof(DistortionWarning));
        OnPropertyChanged(nameof(HasDistortion));
        ExportCommand.NotifyCanExecuteChanged();
    }
}
