using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.App.ViewModels;

/// <summary>One entry of the media library: name, thumbnail and technical data of a <see cref="MediaReference"/>.</summary>
public sealed partial class MediaItemViewModel : ObservableObject
{
    public MediaItemViewModel(MediaReference media, FrameRate projectRate)
    {
        Media = media;
        ProjectRate = projectRate;
        media.PropertyChanged += (_, _) => OnPropertyChanged(string.Empty);
    }

    public MediaReference Media { get; }

    private FrameRate ProjectRate { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThumbnail))]
    public partial string? ThumbnailPath { get; set; }

    public bool HasThumbnail => ThumbnailPath is not null;

    public string Name => Media.Name;

    public bool IsMissing => !Media.Exists;

    public string IconName => Media.Kind switch
    {
        MediaKind.Video => "Video",
        MediaKind.Audio => "Audio",
        _ => "Image",
    };

    public string Duration => Media.Kind == MediaKind.Image || Media.Properties is not { } p ? string.Empty : ProjectRate.Timecode(p.Duration);

    /// <summary>Resolution, codec, frame rate and audio format on one line.</summary>
    public string Details
    {
        get
        {
            var loc = Localizer.Instance;
            if (Media.Properties is not { } p)
            {
                return IsMissing ? loc["Library_Missing"] : string.Empty;
            }

            var parts = new List<string>();
            if (p.Video is { } v)
            {
                parts.Add($"{v.Width}×{v.Height}");
                parts.Add(v.Codec.ToUpperInvariant());
                if (Media.Kind == MediaKind.Video)
                {
                    parts.Add(v.FrameRate.ToString());
                }
            }

            if (p.Audio is { } a)
            {
                parts.Add($"{a.Codec.ToUpperInvariant()} {a.SampleRate / 1000.0:0.#} kHz {(a.Channels == 1 ? loc["Library_Mono"] : a.Channels == 2 ? loc["Library_Stereo"] : a.Channels + " ch")}");
            }

            if (IsMissing)
            {
                parts.Add(loc["Library_Missing"]);
            }

            return string.Join(" · ", parts);
        }
    }
}
