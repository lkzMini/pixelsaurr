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

    /// <summary>How fast the file is played; the voice keeps its pitch.</summary>
    public double Speed { get; init; } = 1;

    /// <summary>The moment of the file that is heard at a moment of the timeline.</summary>
    public MediaTime SourceAt(MediaTime time) => SourceIn + (time - Start).Scaled(Speed);
}

/// <summary>An audio track with its effective mute/solo state and volume.</summary>
public sealed record AudioTrack(bool IsAudible, double Volume, IReadOnlyList<AudioClip> Clips)
{
    /// <summary>A music row that goes down under a voice: when the voice is heard, and the gain it then has.</summary>
    public IReadOnlyList<TimeRange> LowerDuring { get; init; } = [];

    public double LoweredGain { get; init; } = 1;
}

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

    /// <summary>One row alone, at its normal volume even if it is muted.</summary>
    public AudioTimeline Alone(int track) => new([new AudioTrack(true, 1, Tracks[track].Clips)]);

    /// <summary>True when both play the same clips at the same places, so only gains, mute/solo or fades can differ.</summary>
    public bool HasSameLayout(AudioTimeline other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Tracks.Count == other.Tracks.Count
            && Tracks.Zip(other.Tracks).All(pair => pair.First.Clips.Select(Placement).SequenceEqual(pair.Second.Clips.Select(Placement)));

        static (Guid, string, MediaTime, MediaTime, MediaTime, double) Placement(AudioClip clip) =>
            (clip.Id, clip.Path, clip.Start, clip.SourceIn, clip.Duration, clip.Speed);
    }

    /// <param name="profileOf">What was measured in a file; without it the effects that need it are not applied yet.</param>
    /// <param name="originalTrack">A track to hear without its effects, to compare.</param>
    /// <param name="loudnessOf">What was measured in a file; without it music does not go down under the voice yet.</param>
    public static AudioTimeline From(
        VideoDocument document, Guid? onlyTrack = null, Func<string, AudioProfile?>? profileOf = null, Guid? originalTrack = null,
        Func<string, LoudnessEnvelope?>? loudnessOf = null)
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
                    clip.SourceIn - fade.Lead.Scaled(clip.Speed),
                    clip.Duration + fade.Lead + fade.Tail,
                    clip.Volume,
                    MediaTime.Max(clip.FadeIn, fade.In),
                    MediaTime.Max(clip.FadeOut, fade.Out))
                {
                    Speed = clip.Speed,
                    Processing = track.Enhancement.IsActive && track.Id != originalTrack && profileOf?.Invoke(media.Path) is { } profile
                        ? new AudioProcessing(track.Enhancement, profile)
                        : null,
                });
            }

            var audible = !track.IsMuted && (!anySolo || track.IsSolo) && (onlyTrack is null || track.Id == onlyTrack);
            tracks.Add(new AudioTrack(audible, Math.Max(0, track.Volume), clips));
        }

        if (loudnessOf is not null && audioTracks.Any(t => t.Ducks))
        {
            var spoken = SpokenOn(tracks.Where((_, i) => !audioTracks[i].Ducks && tracks[i].IsAudible && tracks[i].Volume > 0), loudnessOf, document.Duration);
            for (var i = 0; i < tracks.Count; i++)
            {
                if (audioTracks[i].Ducks)
                {
                    tracks[i] = tracks[i] with { LowerDuring = spoken, LoweredGain = Math.Pow(10, -audioTracks[i].DuckDecibels / 20) };
                }
            }
        }

        return new AudioTimeline(tracks);
    }

    /// <summary>When somebody speaks on any of the rows.</summary>
    private static List<TimeRange> SpokenOn(IEnumerable<AudioTrack> voices, Func<string, LoudnessEnvelope?> loudnessOf, MediaTime duration)
    {
        var spoken = new List<TimeRange>();
        foreach (var voice in voices)
        {
            if (LoudnessEnvelope.Along(voice.Clips, loudnessOf, duration) is { } levels)
            {
                spoken.AddRange(Silences.Speech(levels).Select(s => new TimeRange(MediaTime.FromSeconds(s.Start), MediaTime.FromSeconds(s.End))));
            }
        }

        var merged = new List<TimeRange>();
        foreach (var range in spoken.OrderBy(r => r.Start))
        {
            if (merged.Count > 0 && range.Start <= merged[^1].End)
            {
                merged[^1] = merged[^1] with { End = MediaTime.Max(merged[^1].End, range.End) };
            }
            else
            {
                merged.Add(range);
            }
        }

        return merged;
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
                    tail = MediaTime.Clamp((length - sound.SourceOut).Scaled(1 / sound.Speed), MediaTime.Zero, transition.End - transition.Cut);
                }

                var fade = fades.GetValueOrDefault(before);
                fades[before] = fade with { Tail = tail, Out = transition.Cut - transition.Start + tail };
            }

            if (transition.Incoming is { LinkedClipId: { } after } incoming
                && document.FindClip(after)?.Clip is { } next && next.Start == incoming.Start)
            {
                var lead = dissolve ? MediaTime.Clamp(next.SourceIn.Scaled(1 / next.Speed), MediaTime.Zero, transition.Cut - transition.Start) : MediaTime.Zero;
                var fade = fades.GetValueOrDefault(after);
                fades[after] = fade with { Lead = lead, In = transition.End - transition.Cut + lead };
            }
        }

        return fades;
    }
}
