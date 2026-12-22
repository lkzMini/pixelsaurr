using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio.Enhancement;

namespace Pixelsaurr.Media.Audio;

/// <summary>A clip that produces sound, already resolved to its media path and audio settings.</summary>
public sealed record AudioClip(
    Guid Id,
    string Path,
    MediaTime Start,
    MediaTime SourceIn,
    MediaTime Duration,
    double Volume,
    MediaTime FadeIn,
    MediaTime FadeOut)
{
    /// <summary>The effects of the clip's track, or null to hear the file as it is.</summary>
    public AudioProcessing? Processing { get; init; }
}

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

    /// <param name="profileOf">What was measured in a file; without it the effects that need it are not applied yet.</param>
    /// <param name="originalTrack">A track to hear without its effects, to compare.</param>
    public static AudioTimeline From(
        VideoDocument document, Guid? onlyTrack = null, Func<string, AudioProfile?>? profileOf = null, Guid? originalTrack = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        var audioTracks = document.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        var anySolo = audioTracks.Any(t => t.IsSolo);
        var tracks = new List<AudioTrack>(audioTracks.Count);
        var fades = TransitionFades(document);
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

                var fade = fades.GetValueOrDefault(clip.Id);
                clips.Add(new AudioClip(
                    clip.Id,
                    media.Path,
                    clip.Start - fade.Lead,
                    clip.SourceIn - fade.Lead,
                    clip.Duration + fade.Lead + fade.Tail,
                    clip.Volume,
                    MediaTime.Max(clip.FadeIn, fade.In),
                    MediaTime.Max(clip.FadeOut, fade.Out))
                {
                    Processing = track.Enhancement.IsActive && track.Id != originalTrack && profileOf?.Invoke(media.Path) is { } profile
                        ? new AudioProcessing(track.Enhancement, profile)
                        : null,
                });
            }

            var audible = !track.IsMuted && (!anySolo || track.IsSolo) && (onlyTrack is null || track.Id == onlyTrack);
            tracks.Add(new AudioTrack(audible, Math.Max(0, track.Volume), clips));
        }

        return new AudioTimeline(tracks);
    }

    private readonly record struct Fade(MediaTime Lead, MediaTime Tail, MediaTime In, MediaTime Out);

    /// <summary>
    /// What the video transitions do to the sound linked to the clips: fades along with the picture, and on a cross
    /// dissolve the two clips also overlap (equal fades) as far as their files have sound beyond the cut.
    /// </summary>
    private static Dictionary<Guid, Fade> TransitionFades(VideoDocument document)
    {
        var fades = new Dictionary<Guid, Fade>();
        var rate = document.Settings.FrameRate;
        foreach (var transition in document.Tracks.SelectMany(t => Transitions.On(t, rate)))
        {
            var dissolve = transition.Kind == TransitionKind.CrossDissolve;
            if (transition.Outgoing is { LinkedClipId: { } before } outgoing
                && document.FindClip(before)?.Clip is { } sound && sound.End == outgoing.End)
            {
                var tail = MediaTime.Zero;
                if (dissolve && document.FindMedia(sound.MediaId)?.SourceLength is { } length)
                {
                    tail = MediaTime.Clamp(length - sound.SourceOut, MediaTime.Zero, transition.End - transition.Cut);
                }

                var fade = fades.GetValueOrDefault(before);
                fades[before] = fade with { Tail = tail, Out = transition.Cut - transition.Start + tail };
            }

            if (transition.Incoming is { LinkedClipId: { } after } incoming
                && document.FindClip(after)?.Clip is { } next && next.Start == incoming.Start)
            {
                var lead = dissolve ? MediaTime.Clamp(next.SourceIn, MediaTime.Zero, transition.Cut - transition.Start) : MediaTime.Zero;
                var fade = fades.GetValueOrDefault(after);
                fades[after] = fade with { Lead = lead, In = transition.End - transition.Cut + lead };
            }
        }

        return fades;
    }
}
