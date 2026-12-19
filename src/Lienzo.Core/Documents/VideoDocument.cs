using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Lienzo.Core.Documents;

public enum MediaKind
{
    Video,
    Audio,
    Image,
}

public enum TrackKind
{
    Video,
    Audio,
}

public sealed record VideoSettings(int Width, int Height, double FramesPerSecond, int SampleRate = 48000)
{
    public static VideoSettings Default => new(1920, 1080, 30);
}

/// <summary>
/// A media file used by the project. External media is referenced by path and never copied.
/// Embedded media (voice-over recordings) is stored inside the .lienzo file.
/// </summary>
public sealed partial class MediaReference : ObservableObject
{
    public MediaReference(MediaKind kind, string path, bool isEmbedded = false)
    {
        Kind = kind;
        Path = path;
        IsEmbedded = isEmbedded;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    public MediaKind Kind { get; }

    /// <summary>Absolute path on disk. For embedded media, where it is extracted while the project is open.</summary>
    [ObservableProperty]
    public partial string Path { get; set; }

    public bool IsEmbedded { get; }

    public bool Exists => File.Exists(Path);
}

public sealed partial class Clip : ObservableObject
{
    public Clip(Guid mediaId, TimeSpan timelineStart, TimeSpan sourceIn, TimeSpan duration)
    {
        MediaId = mediaId;
        TimelineStart = timelineStart;
        SourceIn = sourceIn;
        Duration = duration;
    }

    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid MediaId { get; }

    [ObservableProperty]
    public partial TimeSpan TimelineStart { get; set; }

    /// <summary>Offset into the source media where the clip starts.</summary>
    [ObservableProperty]
    public partial TimeSpan SourceIn { get; set; }

    [ObservableProperty]
    public partial TimeSpan Duration { get; set; }

    /// <summary>Linear gain, 1 = unchanged.</summary>
    [ObservableProperty]
    public partial double Volume { get; set; } = 1;

    [ObservableProperty]
    public partial TimeSpan FadeIn { get; set; }

    [ObservableProperty]
    public partial TimeSpan FadeOut { get; set; }

    /// <summary>The audio clip linked to this video clip (or vice versa); null once "Separate audio" is applied.</summary>
    [ObservableProperty]
    public partial Guid? LinkedClipId { get; set; }

    public TimeSpan TimelineEnd => TimelineStart + Duration;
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

    public ObservableCollection<Clip> Clips { get; } = [];
}

public sealed class VideoDocument : Document
{
    public VideoDocument(string title, VideoSettings settings)
        : base(title)
    {
        Settings = settings;
    }

    public override DocumentKind Kind => DocumentKind.Video;

    public VideoSettings Settings { get; }

    public ObservableCollection<MediaReference> Media { get; } = [];

    /// <summary>Video tracks first (top track is drawn last), then audio tracks.</summary>
    public ObservableCollection<Track> Tracks { get; } = [];

    public IEnumerable<MediaReference> MissingMedia => Media.Where(m => !m.Exists);

    public static VideoDocument CreateBlank(string title, VideoSettings settings, string videoTrackName, string audioTrackName)
    {
        var document = new VideoDocument(title, settings);
        document.Tracks.Add(new Track(TrackKind.Video, videoTrackName));
        document.Tracks.Add(new Track(TrackKind.Audio, audioTrackName));
        return document;
    }
}
