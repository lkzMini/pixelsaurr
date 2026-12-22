using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Export;

namespace Pixelsaurr.App.ViewModels;

/// <summary>A ready-made answer to "what do you want the video for?". Null side = there is no picture.</summary>
public sealed record ExportPreset(ExportFormat Format, int? ShortSide, string Icon, string Title, string Description);

/// <summary>How to export a video: four presets in plain language, and every setting under "advanced".</summary>
public sealed partial class ExportVideoViewModel : DialogViewModel<ExportSettings>
{
    private const int ProjectSize = 0;
    private const int CustomSize = -1;
    private static readonly int[] SoundKilobits = [128, 192, 256, 320];

    private readonly VideoSettings _project;
    private readonly MediaTime _duration;
    private readonly bool _isAudible;
    private bool _applyingPreset;

    /// <param name="isAudible">Something would be heard: without it there is no point in exporting only the sound.</param>
    public ExportVideoViewModel(VideoSettings project, MediaTime duration, bool isAudible)
    {
        _project = project;
        _duration = duration;
        _isAudible = isAudible;
        Presets =
        [
            Preset(ExportFormat.Mp4, 1080, "Video", "Full"),
            Preset(ExportFormat.Mp4, 720, "Video", "Light"),
            Preset(ExportFormat.WebM, 1080, "Video", "Web"),
            Preset(ExportFormat.Mp3, null, "Audio", "Sound"),
        ];
        Formats = [.. Enum.GetValues<ExportFormat>().Select(f => new Choice<ExportFormat>(f, Loc["VideoExportFormat_" + f]))];
        Sizes =
        [
            new(ProjectSize, Loc.Format("VideoExport_SameSize", project.Width, project.Height)),
            new(2160, "4K (2160p)"), new(1440, "1440p"), new(1080, "Full HD (1080p)"), new(720, "HD (720p)"), new(480, "480p"),
            new(CustomSize, Loc["VideoExport_CustomSize"]),
        ];
        Rates =
        [
            new(null, Loc.Format("VideoExport_SameRate", project.FrameRate.Value.ToString("0.###", Loc.Culture))),
            .. new[] { FrameRate.Fps24, FrameRate.Fps25, FrameRate.Fps30, FrameRate.Fps50, FrameRate.Fps60 }
                .Select(r => new Choice<FrameRate?>(r, r.Value.ToString("0.###", Loc.Culture))),
        ];
        Qualities =
        [
            .. Enum.GetValues<ExportQuality>().Select(q => new Choice<ExportQuality?>(q, Loc["VideoExportQuality_" + q])),
            new(null, Loc["VideoExport_QualityFixed"]),
        ];
        SoundQualities = [.. SoundKilobits.Select(k => new Choice<int>(k, $"{k} kbps"))];

        CustomHeight = project.Height;
        Format = Formats[0];
        Size = Sizes[0];
        Rate = Rates[0];
        Quality = Qualities.First(q => q.Value == ExportQuality.Good);
        SoundQuality = SoundQualities[1];
        SelectedPreset = Presets[Math.Min(project.Width, project.Height) <= 720 ? 1 : 0];

        ExportPreset Preset(ExportFormat format, int? side, string icon, string name) =>
            new(format, side, icon, Loc[$"VideoExport_{name}Title"], Loc[$"VideoExport_{name}Text"]);
    }

    public IReadOnlyList<ExportPreset> Presets { get; }

    public IReadOnlyList<Choice<ExportFormat>> Formats { get; }

    public IReadOnlyList<Choice<int>> Sizes { get; }

    public IReadOnlyList<Choice<FrameRate?>> Rates { get; }

    public IReadOnlyList<Choice<ExportQuality?>> Qualities { get; }

    public IReadOnlyList<Choice<int>> SoundQualities { get; }

    /// <summary>Null once the advanced options no longer match any preset.</summary>
    [ObservableProperty]
    public partial ExportPreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial bool ShowsAdvanced { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVideo), nameof(HasFixedRate), nameof(HasCustomHeight), nameof(HasSoundQuality), nameof(Summary), nameof(Note), nameof(CanExport))]
    public partial Choice<ExportFormat> Format { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomHeight), nameof(Summary), nameof(Note))]
    public partial Choice<int> Size { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(Note))]
    public partial int CustomHeight { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial Choice<FrameRate?> Rate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFixedRate))]
    public partial Choice<ExportQuality?> Quality { get; set; }

    /// <summary>Megabits per second, for a fixed bit rate.</summary>
    [ObservableProperty]
    public partial double VideoMegabits { get; set; } = 8;

    [ObservableProperty]
    public partial Choice<int> SoundQuality { get; set; }

    [ObservableProperty]
    public partial bool UseHardware { get; set; } = true;

    public bool HasVideo => ExportSettings.IsVideo(Format.Value);

    public bool HasCustomHeight => HasVideo && Size.Value == CustomSize;

    public bool HasFixedRate => HasVideo && Quality.Value is null;

    public bool HasSoundQuality => Format.Value != ExportFormat.Wav;

    public bool CanExport => HasVideo || _isAudible;

    /// <summary>What will come out, in one line.</summary>
    public string Summary
    {
        get
        {
            var time = TimeSpan.FromSeconds(Math.Ceiling(_duration.TotalSeconds)).ToString(_duration.TotalSeconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss", Loc.Culture);
            if (!HasVideo)
            {
                return Loc.Format("VideoExport_SummarySound", time);
            }

            var (width, height) = PictureSize;
            return Loc.Format("VideoExport_Summary", width, height, (Rate.Value ?? _project.FrameRate).Value.ToString("0.###", Loc.Culture), time);
        }
    }

    /// <summary>Something worth knowing before starting, or empty.</summary>
    public string Note => !HasVideo ? (_isAudible ? string.Empty : Loc["VideoExport_NoSound"])
        : PictureSize.Height > _project.Height + 1 ? Loc.Format("VideoExport_Enlarged", _project.Width, _project.Height)
        : string.Empty;

    private (int Width, int Height) PictureSize => Size.Value switch
    {
        ProjectSize => ExportSettings.SizeFor(_project.Width, _project.Height, null),
        CustomSize => ExportSettings.SizeForHeight(_project.Width, _project.Height, CustomHeight),
        var side => ExportSettings.SizeFor(_project.Width, _project.Height, side),
    };

    protected override ExportSettings? BuildResult()
    {
        if (!CanExport)
        {
            return null;
        }

        var (width, height) = PictureSize;
        return new ExportSettings(
            Format.Value, width, height, Rate.Value ?? _project.FrameRate, Quality.Value ?? ExportQuality.Good,
            HasFixedRate ? (int)Math.Round(Math.Clamp(VideoMegabits, 0.1, 200) * 1000) : null, SoundQuality.Value, UseHardware);
    }

    partial void OnSelectedPresetChanged(ExportPreset? value)
    {
        if (value is null)
        {
            return;
        }

        _applyingPreset = true;
        Format = Formats.First(f => f.Value == value.Format);
        if (value.ShortSide is { } side)
        {
            Size = Sizes.First(s => s.Value == side);
        }

        _applyingPreset = false;
    }

    partial void OnFormatChanged(Choice<ExportFormat> value) => MatchPreset();

    partial void OnSizeChanged(Choice<int> value) => MatchPreset();

    private void MatchPreset()
    {
        if (!_applyingPreset && Presets is not null && Size is not null)
        {
            SelectedPreset = Presets.FirstOrDefault(p => p.Format == Format.Value && (p.ShortSide is null || p.ShortSide == Size.Value));
        }
    }
}
