using Lienzo.Core.Documents;
using Lienzo.Core.Timeline;

namespace Lienzo.Media.Audio;

/// <summary>A clip that produces sound, already resolved to its media path and audio settings.</summary>
public sealed record AudioClip(
    Guid Id,
    string Path,
    MediaTime Start,
    MediaTime SourceIn,
    MediaTime Duration,
    double Volume,
    MediaTime FadeIn,
    MediaTime FadeOut);

/// <summary>An audio track with its effective mute/solo state and volume.</summary>
public sealed record AudioTrack(bool IsAudible, double Volume, IReadOnlyList<AudioClip> Clips);

/// <summary>
/// An immutable copy of the audio part of the timeline, built on the UI thread so the mixer never reads collections that
/// are being edited. Only clips on audio tracks produce sound: a video with sound has its audio as a linked clip on an
/// audio track, and after "Separate audio" that clip stays on its audio track, so it is never mixed twice.
/// </summary>
public sealed class AudioTimeline
{
    private AudioTimeline(IReadOnlyList<AudioTrack> tracks)
    {
        Tracks = tracks;
    }

    public IReadOnlyList<AudioTrack> Tracks { get; }

    public static AudioTimeline Empty { get; } = new([]);

    public bool HasAudio => Tracks.Any(t => t.Clips.Count > 0);

    /// <summary>True when both play the same clips at the same places, so only gains, mute/solo or fades can differ.</summary>
    public bool HasSameLayout(AudioTimeline other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Tracks.Count == other.Tracks.Count
            && Tracks.Zip(other.Tracks).All(pair => pair.First.Clips.Select(Placement).SequenceEqual(pair.Second.Clips.Select(Placement)));

        static (Guid, string, MediaTime, MediaTime, MediaTime) Placement(AudioClip clip) =>
            (clip.Id, clip.Path, clip.Start, clip.SourceIn, clip.Duration);
    }

    public static AudioTimeline From(VideoDocument document, Guid? onlyTrack = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var audioTracks = document.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        var anySolo = audioTracks.Any(t => t.IsSolo);
        var tracks = new List<AudioTrack>(audioTracks.Count);
        foreach (var track in audioTracks)
        {
            var clips = new List<AudioClip>();
            foreach (var clip in track.Clips)
            {
                if (clip.Duration <= MediaTime.Zero)
                {
                    continue;
                }

                var media = document.FindMedia(clip.MediaId);
                if (media is null || string.IsNullOrEmpty(media.Path))
                {
                    continue;
                }

                clips.Add(new AudioClip(
                    clip.Id,
                    media.Path,
                    clip.Start,
                    clip.SourceIn,
                    clip.Duration,
                    clip.Volume,
                    clip.FadeIn,
                    clip.FadeOut));
            }

            var audible = !track.IsMuted && (!anySolo || track.IsSolo) && (onlyTrack is null || track.Id == onlyTrack);
            tracks.Add(new AudioTrack(audible, Math.Max(0, track.Volume), clips));
        }

        return new AudioTimeline(tracks);
    }
}
