using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Speed, light and color of the selected clip.</summary>
public sealed partial class VideoDocumentViewModel
{
    /// <summary>The selected clip when it is a video or a sound, which can be played at another speed.</summary>
    private Clip? SpeedClip => _selectedClips.Count == 1 && _document.FindClip(_selectedClips.First()) is { Clip: var clip }
        && clip.Title is null && !clip.Frozen && _document.FindMedia(clip.MediaId)?.SourceLength is not null ? clip : null;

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

    /// <summary>The selected clip, or the picture linked to the selected sound, when its light and color can change.</summary>
    private Clip? ColorClip
    {
        get
        {
            if (_selectedClips.Count != 1 || _document.FindClip(_selectedClips.First()) is not { } found)
            {
                return null;
            }

            var picture = found.Track.Kind == TrackKind.Video ? found
                : found.Clip.LinkedClipId is { } partner ? _document.FindClip(partner) : null;
            return picture is { Track.Kind: TrackKind.Video, Clip: { Title: null } clip } ? clip : null;
        }
    }

    public bool ShowsColor => ColorClip is not null;

    public bool HasColorChanges => ColorClip?.Color is not null;

    public double ClipBrightness
    {
        get => ColorClip?.Color?.Brightness ?? 0;
        set => Recolor("Brightness", ClipBrightness, value, (c, v) => c with { Brightness = v });
    }

    public double ClipContrast
    {
        get => ColorClip?.Color?.Contrast ?? 0;
        set => Recolor("Contrast", ClipContrast, value, (c, v) => c with { Contrast = v });
    }

    public double ClipSaturation
    {
        get => ColorClip?.Color?.Saturation ?? 0;
        set => Recolor("Saturation", ClipSaturation, value, (c, v) => c with { Saturation = v });
    }

    public double ClipWarmth
    {
        get => ColorClip?.Color?.Warmth ?? 0;
        set => Recolor("Warmth", ClipWarmth, value, (c, v) => c with { Warmth = v });
    }

    public string ClipBrightnessText => Signed(ClipBrightness);

    public string ClipContrastText => Signed(ClipContrast);

    public string ClipSaturationText => Signed(ClipSaturation);

    public string ClipWarmthText => Signed(ClipWarmth);

    private static string Signed(double value) => string.Create(Loc.Culture, $"{value:+0;−0;0}");

    [RelayCommand]
    private void ResetColor()
    {
        if (ColorClip is { Color: { } color } clip)
        {
            SetClipValue<ClipColor?>(clip.Id, "Color.Reset", color, null, (c, v) => c with { Color = v }, "Cmd_ClipColor");
        }
    }

    private void Recolor(string control, double old, double value, Func<ClipColor, double, ClipColor> with)
    {
        value = Math.Clamp(Math.Round(value), -100, 100);
        if (value == old || ColorClip is not { } clip)
        {
            return;
        }

        var changed = with(clip.Color ?? new ClipColor(), value);
        SetClipValue(clip.Id, $"Color.{control}", clip.Color, changed.IsNeutral ? null : changed, (c, v) => c with { Color = v }, "Cmd_ClipColor");
    }
}
