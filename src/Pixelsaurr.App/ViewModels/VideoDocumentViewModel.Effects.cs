using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Speed of the selected clip.</summary>
public sealed partial class VideoDocumentViewModel
{
    /// <summary>The selected clip when it is a video or a sound, which can be played at another speed.</summary>
    private Clip? SpeedClip => _selectedClips.Count == 1 && _document.FindClip(_selectedClips.First()) is { Clip: var clip }
        && clip.Title is null && _document.FindMedia(clip.MediaId)?.SourceLength is not null ? clip : null;

    public bool ShowsSpeed => SpeedClip is not null;

    public decimal? ClipSpeedPercent
    {
        get => SpeedClip is { } clip ? Math.Round((decimal)clip.Speed * 100) : null;
        set
        {
            if (value is { } percent && percent != ClipSpeedPercent)
            {
                SetSpeed((double)percent / 100);
            }
        }
    }

    [RelayCommand]
    private void SetSpeed(double speed)
    {
        if (SpeedClip is { } clip)
        {
            ApplyEdit(TimelineEditor.SetSpeed(_document, clip.Id, speed), "Cmd_ClipSpeed");
            OnClipPropertiesChanged();
        }
    }
}
