using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using Pixelsaurr.Core.Commands;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using SkiaSharp;

namespace Pixelsaurr.App.ViewModels;

/// <summary>Adding titles to the timeline and changing the selected one: words, font, size, color, shadow, border, position and fades.</summary>
public sealed partial class VideoDocumentViewModel
{
    private IReadOnlyList<string>? _fonts;

    public IReadOnlyList<string> Fonts => _fonts ??= SKFontManager.Default.GetFontFamilies().Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    public bool ShowsTitleProperties => TitleSelection is not null;

    private (Track Track, Clip Clip)? TitleSelection =>
        _selectedClips.Count == 1 && _document.FindClip(_selectedClips.First()) is { Clip.Title: not null } found ? found : null;

    private TitleSettings? TitleOfSelection => TitleSelection?.Clip.Title;

    public string TitleText
    {
        get => TitleOfSelection?.Text ?? string.Empty;
        set
        {
            value ??= string.Empty;
            if (TitleOfSelection is { } title && title.Text != value)
            {
                SetTitleValue("Text", title.Text, value, (s, v) => s with { Text = v });
            }
        }
    }

    public string? TitleFont
    {
        get => TitleOfSelection?.FontFamily;
        set
        {
            if (value is not null && TitleOfSelection is { } title && title.FontFamily != value)
            {
                SetTitleValue("FontFamily", title.FontFamily, value, (s, v) => s with { FontFamily = v });
            }
        }
    }

    public double TitleFontSize
    {
        get => TitleOfSelection?.FontSize ?? 72;
        set
        {
            var size = Math.Clamp(Math.Round(value, 1), 4, 2000);
            if (TitleOfSelection is { } title && Math.Abs(title.FontSize - size) > 0.001)
            {
                SetTitleValue("FontSize", title.FontSize, size, (s, v) => s with { FontSize = v });
            }
        }
    }

    public Color TitleColor
    {
        get => TitleOfSelection is { } title ? VectorDocumentViewModel.ToColor(title.Color) : Colors.White;
        set
        {
            var color = VectorDocumentViewModel.ToRgba(value);
            if (TitleOfSelection is { } title && title.Color != color)
            {
                SetTitleValue("Color", title.Color, color, (s, v) => s with { Color = v });
            }
        }
    }

    public bool TitleShadow
    {
        get => TitleOfSelection?.Shadow ?? false;
        set
        {
            if (TitleOfSelection is { } title && title.Shadow != value)
            {
                SetTitleValue("Shadow", title.Shadow, value, (s, v) => s with { Shadow = v });
            }
        }
    }

    public Color TitleShadowColor
    {
        get => TitleOfSelection is { } title ? VectorDocumentViewModel.ToColor(title.ShadowColor) : Color.FromArgb(200, 0, 0, 0);
        set
        {
            var color = VectorDocumentViewModel.ToRgba(value);
            if (TitleOfSelection is { } title && title.ShadowColor != color)
            {
                SetTitleValue("ShadowColor", title.ShadowColor, color, (s, v) => s with { ShadowColor = v });
            }
        }
    }

    public bool TitleBorder
    {
        get => TitleOfSelection?.Border ?? false;
        set
        {
            if (TitleOfSelection is { } title && title.Border != value)
            {
                SetTitleValue("Border", title.Border, value, (s, v) => s with { Border = v });
            }
        }
    }

    public Color TitleBorderColor
    {
        get => TitleOfSelection is { } title ? VectorDocumentViewModel.ToColor(title.BorderColor) : Colors.Black;
        set
        {
            var color = VectorDocumentViewModel.ToRgba(value);
            if (TitleOfSelection is { } title && title.BorderColor != color)
            {
                SetTitleValue("BorderColor", title.BorderColor, color, (s, v) => s with { BorderColor = v });
            }
        }
    }

    public double TitleBorderWidth
    {
        get => TitleOfSelection?.BorderWidth ?? 3;
        set
        {
            var width = Math.Clamp(Math.Round(value, 1), 0, 100);
            if (TitleOfSelection is { } title && Math.Abs(title.BorderWidth - width) > 0.001)
            {
                SetTitleValue("BorderWidth", title.BorderWidth, width, (s, v) => s with { BorderWidth = v });
            }
        }
    }

    public double TitleXPercent
    {
        get => Math.Round((TitleOfSelection?.X ?? 0.5) * 100);
        set
        {
            var x = Math.Clamp(Math.Round(value), 0, 100) / 100.0;
            if (TitleOfSelection is { } title && Math.Abs(title.X - x) > 0.0005)
            {
                SetTitleValue("X", title.X, x, (s, v) => s with { X = v });
            }
        }
    }

    public string TitleXText => $"{TitleXPercent:0} %";

    public double TitleYPercent
    {
        get => Math.Round((TitleOfSelection?.Y ?? 0.85) * 100);
        set
        {
            var y = Math.Clamp(Math.Round(value), 0, 100) / 100.0;
            if (TitleOfSelection is { } title && Math.Abs(title.Y - y) > 0.0005)
            {
                SetTitleValue("Y", title.Y, y, (s, v) => s with { Y = v });
            }
        }
    }

    public string TitleYText => $"{TitleYPercent:0} %";

    public decimal? TitleFadeInSeconds
    {
        get => TitleSelection is { Clip: var clip } ? FadeSeconds(clip, clip.FadeIn) : null;
        set
        {
            if (TitleSelection is { Clip: var clip } && value is { } seconds && seconds != FadeSeconds(clip, clip.FadeIn))
            {
                SetClipValue(clip.Id, "Title.FadeIn", clip.FadeIn, ToFade(clip, seconds), (c, v) => c with { FadeIn = v }, "Cmd_EditTitle");
            }
        }
    }

    public decimal? TitleFadeOutSeconds
    {
        get => TitleSelection is { Clip: var clip } ? FadeSeconds(clip, clip.FadeOut) : null;
        set
        {
            if (TitleSelection is { Clip: var clip } && value is { } seconds && seconds != FadeSeconds(clip, clip.FadeOut))
            {
                SetClipValue(clip.Id, "Title.FadeOut", clip.FadeOut, ToFade(clip, seconds), (c, v) => c with { FadeOut = v }, "Cmd_EditTitle");
            }
        }
    }

    [RelayCommand]
    private void AddTitle()
    {
        var title = new TitleSettings
        {
            Text = Loc["Title_DefaultText"],
            FontFamily = DefaultTitleFont(),
            FontSize = Math.Clamp(Math.Round(_document.Settings.Height * 72 / 1080.0), 8, 2000),
        };
        var start = MediaTime.Max(Rate.SnapToFrame(Playhead), MediaTime.Zero);
        var (track, isNew) = TitleTrackAt(start, TimelineEditor.StillDuration);
        var media = new MediaReference(MediaKind.Title, string.Empty);
        var steps = new List<IUndoableCommand>
        {
            new InsertItemCommand<MediaReference>(_document.Media, _document.Media.Count, media, "Cmd_AddTitle"),
        };
        if (isNew)
        {
            var index = _document.Tracks.ToList().FindLastIndex(t => t.Kind == TrackKind.Video) + 1;
            steps.Add(new InsertItemCommand<Track>(_document.Tracks, index, track, "Cmd_AddTitle"));
        }

        var edit = TimelineEditor.AddTitle(_document, media.Id, title, track, start);
        steps.Add(new TimelineEditCommand(_document, edit, "Cmd_AddTitle"));
        Execute(new CompositeCommand("Cmd_AddTitle", steps));

        if (edit.ResultingClipIds is [var clipId])
        {
            _selectedClips.Clear();
            _selectedClips.Add(clipId);
            SelectionChanged();
        }

        SeekTo(Playhead);
    }

    /// <summary>
    /// The topmost free row above the first one, or a new row. Never the first: it holds the video, and clips added from
    /// the library go after whatever is on it.
    /// </summary>
    private (Track Track, bool IsNew) TitleTrackAt(MediaTime start, MediaTime length)
    {
        foreach (var track in _document.Tracks.Where(t => t.Kind == TrackKind.Video).Skip(1).Where(t => !t.IsSubtitles).Reverse())
        {
            if (!track.Clips.Any(c => c.Start < start + length && start < c.End))
            {
                return (track, false);
            }
        }

        var count = _document.Tracks.Count(t => t.Kind == TrackKind.Video);
        return (new Track(TrackKind.Video, Loc.Format("Doc_VideoTrackN", count + 1)), true);
    }

    private string DefaultTitleFont()
    {
        var fonts = Fonts;
        foreach (var preferred in new[] { "Segoe UI", "Arial", "DejaVu Sans", "Liberation Sans" })
        {
            if (fonts.Contains(preferred, StringComparer.OrdinalIgnoreCase))
            {
                return fonts.First(f => string.Equals(f, preferred, StringComparison.OrdinalIgnoreCase));
            }
        }

        return fonts.Count > 0 ? fonts[0] : SKTypeface.Default.FamilyName;
    }

    private void SetTitleValue<T>(string property, T oldValue, T newValue, Func<TitleSettings, T, TitleSettings> with)
    {
        if (TitleSelection is not { Clip: var clip })
        {
            return;
        }

        SetClipValue(clip.Id, $"Title.{property}", oldValue, newValue, (c, v) => c with { Title = with(c.Title!, v) }, "Cmd_EditTitle");
    }

    private void RaiseTitleProperties()
    {
        foreach (var name in new[]
        {
            nameof(ShowsTitleProperties), nameof(ShowsClipProperties), nameof(ShowsNoProperties), nameof(ShowsSoundPanels),
            nameof(TitleText), nameof(TitleFont), nameof(TitleFontSize), nameof(TitleColor),
            nameof(TitleShadow), nameof(TitleShadowColor), nameof(TitleBorder), nameof(TitleBorderColor), nameof(TitleBorderWidth),
            nameof(TitleXPercent), nameof(TitleXText), nameof(TitleYPercent), nameof(TitleYText),
            nameof(TitleFadeInSeconds), nameof(TitleFadeOutSeconds), nameof(IsSubtitleSelected),
        })
        {
            OnPropertyChanged(name);
        }
    }
}
