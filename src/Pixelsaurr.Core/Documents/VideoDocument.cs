using System.Collections.Immutable;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Pixelsaurr.Core.Timeline;

namespace Pixelsaurr.Core.Documents;

public enum MediaKind
{
    Video,
    Audio,
    Image,
    Title,
}

public enum TrackKind
{
    Video,
    Audio,
}

public sealed record VideoSettings(int Width, int Height, FrameRate FrameRate, int SampleRate = 48000)
{
    public static VideoSettings Default => new(1920, 1080, FrameRate.Fps30);
}

public sealed record VideoStreamProperties(string Codec, int Width, int Height, FrameRate FrameRate);

public sealed record AudioStreamProperties(string Codec, int SampleRate, int Channels);

/// <summary>Technical data of a media file, kept in the project so the library still shows it when the file is missing.</summary>
public sealed record MediaProperties(MediaTime Duration, string Container, VideoStreamProperties? Video, AudioStreamProperties? Audio);

/// <summary>
/// A media file used by the project. External media is referenced by path and never copied.
/// Embedded media (voice-over recordings) is stored inside the .pixelsaurr file.
/// </summary>
public sealed partial class MediaReference : ObservableObject
{
    /// <summary>How long a still image lasts when it is added to the timeline.</summary>
    public static readonly MediaTime DefaultStillDuration = new(5 * MediaTime.TicksPerSecond);

    public MediaReference(MediaKind kind, string path, bool isEmbedded = false, MediaProperties? properties = null)
    {
        Kind = kind;
        Path = path;
        IsEmbedded = isEmbedded;
        Properties = properties;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    public MediaKind Kind { get; }

    /// <summary>Absolute path on disk. For embedded media, where it is extracted while the project is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Exists))]
    public partial string Path { get; set; }

    [ObservableProperty]
    public partial MediaProperties? Properties { get; set; }

    public bool IsEmbedded { get; }

    /// <summary>The file name, also when the project was made on the other system and the path is not one of this one.</summary>
    public string Name => System.IO.Path.IsPathFullyQualified(Path) ? System.IO.Path.GetFileName(Path) : Path[(Path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>Titles have no file: they always exist.</summary>
    public bool Exists => Kind == MediaKind.Title || File.Exists(Path);

    public bool HasVideo => Kind != MediaKind.Audio;

    public bool HasAudio => Kind == MediaKind.Video && Properties?.Audio is not null || Kind == MediaKind.Audio;

    /// <summary>Length of the source; null for stills and titles, which can be stretched freely.</summary>
    public MediaTime? SourceLength => Kind is MediaKind.Image or MediaKind.Title ? null : Properties?.Duration;
}

/// <summary>How a title clip is written and where: sizes and offsets are pixels of the project frame, the position is a fraction of it.</summary>
public sealed record TitleSettings
{
    public string Text { get; init; } = string.Empty;

    public string FontFamily { get; init; } = string.Empty;

    public double FontSize { get; init; } = 72;

    public RgbaColor Color { get; init; } = RgbaColor.White;

    public bool Shadow { get; init; }

    public RgbaColor ShadowColor { get; init; } = new(0, 0, 0, 200);

    public bool Border { get; init; }

    public RgbaColor BorderColor { get; init; } = RgbaColor.Black;

    public double BorderWidth { get; init; } = 3;

    /// <summary>Horizontal centre of the text, 0 = left edge, 1 = right edge.</summary>
    public double X { get; init; } = 0.5;

    /// <summary>Vertical centre of the text, 0 = top edge, 1 = bottom edge.</summary>
    public double Y { get; init; } = 0.85;
}

/// <summary>A flag on the timeline, to come back to a place.</summary>
public sealed record Marker(MediaTime Time, string Name);

/// <summary>The light and color of a clip's picture, each from -100 to 100 with 0 meaning as filmed.</summary>
public sealed record ClipColor
{
    public double Brightness { get; init; }

    public double Contrast { get; init; }

    public double Saturation { get; init; }

    /// <summary>Above zero warmer (more orange), below zero colder (more blue).</summary>
    public double Warmth { get; init; }

    public bool IsNeutral => Brightness == 0 && Contrast == 0 && Saturation == 0 && Warmth == 0;

    public ClipColor Clamped() => new()
    {
        Brightness = Math.Clamp(Brightness, -100, 100),
        Contrast = Math.Clamp(Contrast, -100, 100),
        Saturation = Math.Clamp(Saturation, -100, 100),
        Warmth = Math.Clamp(Warmth, -100, 100),
    };
}

/// <summary>
/// A piece of media placed on a track. Clips are immutable: an edit replaces them (see <see cref="TimelineEditor"/>), which
/// makes undo a swap of two arrays. All times are on the project's frame grid.
/// </summary>
public sealed record Clip(Guid Id, Guid MediaId, MediaTime Start, MediaTime SourceIn, MediaTime Duration)
{
    /// <summary>Linear gain, 1 = unchanged (used from phase 5).</summary>
    public double Volume { get; init; } = 1;

    public MediaTime FadeIn { get; init; }

    public MediaTime FadeOut { get; init; }

    /// <summary>Video clips: the transition with the clip before, or the fade in when none touches it.</summary>
    public Transition? TransitionIn { get; init; }

    /// <summary>Video clips: the fade out when no clip touches the end.</summary>
    public Transition? TransitionOut { get; init; }

    /// <summary>The audio clip linked to this video clip (or vice versa); null once the audio is separated.</summary>
    public Guid? LinkedClipId { get; init; }

    /// <summary>What a title clip says and how it looks; null for every other clip.</summary>
    public TitleSettings? Title { get; init; }

    public MediaTime End => Start + Duration;

    public const double MinSpeed = 0.25;
    public const double MaxSpeed = 4;

    /// <summary>How fast the file is played: 2 is twice as fast. <see cref="Duration"/> is what it lasts on the timeline.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>Changes of light and color of the picture; null as filmed.</summary>
    public ClipColor? Color { get; init; }

    /// <summary>A still of the file at <see cref="SourceIn"/>, held as long as the clip lasts.</summary>
    public bool Frozen { get; init; }

    public MediaTime SourceOut => Frozen ? SourceIn : SourceIn + Duration.Scaled(Speed);

    public bool Contains(MediaTime time) => time >= Start && time < End;

    public MediaTime ToSourceTime(MediaTime timelineTime) => Frozen ? SourceIn : SourceIn + (timelineTime - Start).Scaled(Speed);
}

public sealed partial class Track : ObservableObject
{
    public Track(TrackKind kind, string name)
    {
        Kind = kind;
        Name = name;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    public TrackKind Kind { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    [ObservableProperty]
    public partial bool IsSolo { get; set; }

    [ObservableProperty]
    public partial double Volume { get; set; } = 1;

    /// <summary>Audio tracks: this row (music) goes down while there is a voice on the other audio rows.</summary>
    [ObservableProperty]
    public partial bool Ducks { get; set; }

    /// <summary>How far down it goes, in decibels.</summary>
    [ObservableProperty]
    public partial double DuckDecibels { get; set; } = DefaultDuckDecibels;

    /// <summary>Video tracks: the titles on it are the subtitles of the video.</summary>
    public bool IsSubtitles { get; init; }

    public const double DefaultDuckDecibels = 12;
    public const double MinDuckDecibels = 3;
    public const double MaxDuckDecibels = 30;

    /// <summary>Audio tracks: the sound improvements, heard while playing without touching the files.</summary>
    [ObservableProperty]
    public partial AudioEnhancement Enhancement { get; set; } = AudioEnhancement.Off;

    /// <summary>Clips sorted by start time; never overlapping.</summary>
    [ObservableProperty]
    public partial ImmutableArray<Clip> Clips { get; set; } = [];

    public MediaTime End => Clips.IsEmpty ? MediaTime.Zero : Clips[^1].End;
}

public sealed class VideoDocument : Document
{
    public VideoDocument(string title, VideoSettings settings)
        : base(title)
    {
        Settings = settings;
        Tracks.CollectionChanged += (_, _) => RaiseTimelineChanged();
    }

    public override DocumentKind Kind => DocumentKind.Video;

    public VideoSettings Settings { get; }

    public ObservableCollection<MediaReference> Media { get; } = [];

    /// <summary>Video tracks first (top track is drawn last), then audio tracks.</summary>
    public ObservableCollection<Track> Tracks { get; } = [];

    private ImmutableArray<Marker> _markers = [];

    /// <summary>Sorted by time.</summary>
    public ImmutableArray<Marker> Markers
    {
        get => _markers;
        set
        {
            _markers = value;
            RaiseTimelineChanged();
        }
    }

    /// <summary>The audio track voice-over takes go to; null until the first one.</summary>
    public Guid? VoiceTrackId { get; set; }

    /// <summary>Raised after clips, tracks or their properties change (an edit, an undo or a redo).</summary>
    public event EventHandler? TimelineChanged;

    public IEnumerable<MediaReference> MissingMedia => Media.Where(m => !m.Exists);

    /// <summary>End of the last clip on any track.</summary>
    public MediaTime Duration => Tracks.Select(t => t.End).DefaultIfEmpty().Max();

    public MediaReference? FindMedia(Guid id) => Media.FirstOrDefault(m => m.Id == id);

    public (Track Track, Clip Clip)? FindClip(Guid id)
    {
        foreach (var track in Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (clip.Id == id)
                {
                    return (track, clip);
                }
            }
        }

        return null;
    }

    public void RaiseTimelineChanged() => TimelineChanged?.Invoke(this, EventArgs.Empty);

    public static VideoDocument CreateBlank(string title, VideoSettings settings, string videoTrackName, string audioTrackName)
    {
        var document = new VideoDocument(title, settings);
        document.Tracks.Add(new Track(TrackKind.Video, videoTrackName));
        document.Tracks.Add(new Track(TrackKind.Audio, audioTrackName));
        return document;
    }
}
