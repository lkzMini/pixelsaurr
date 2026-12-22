namespace Lienzo.App.ViewModels;

public sealed partial class VideoDocumentViewModel
{
    public bool IsTimelineEmpty => _document.Tracks.All(t => t.Clips.IsEmpty);

    /// <summary>One line above the timeline saying what to do next.</summary>
    public string NextStep => Loc[RecordingState switch
    {
        RecordingState.Countdown => "Next_Countdown",
        RecordingState.Recording => "Next_Recording",
        _ when IsTimelineEmpty && !HasMedia => "Next_Import",
        _ when IsTimelineEmpty => "Next_AddClip",
        _ when HasSelection => "Next_Clip",
        _ => "Next_Play",
    }];

    private void InitializeHints()
    {
        _document.TimelineChanged += (_, _) => RaiseHints();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(HasSelection) or nameof(HasMedia) or nameof(RecordingState))
            {
                RaiseHints();
            }
        };
    }

    private void RaiseHints()
    {
        OnPropertyChanged(nameof(IsTimelineEmpty));
        OnPropertyChanged(nameof(NextStep));
    }
}
