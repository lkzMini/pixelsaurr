using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Media.Audio;
using Pixelsaurr.Media.Audio.Enhancement;

namespace Pixelsaurr.App.ViewModels;

/// <summary>What the audio rows draw: the sound as it will be heard, and where it will be distorted.</summary>
public sealed partial class VideoDocumentViewModel
{
    private readonly Dictionary<(Guid Track, string Path), ImprovedPeaks> _improved = [];
    private const int ExistenceMilliseconds = 2000;

    private readonly Dictionary<string, (bool Exists, long At)> _existence = new(StringComparer.Ordinal);
    private (AudioTimeline? Timeline, Dictionary<Guid, AudioClip> ById) _playedClips = (null, []);
    private string? _distortionWarning;

    /// <summary>Completes when the improved waveforms asked for so far are drawn whole.</summary>
    public Task ImprovedWaveformsReady => Task.WhenAll(_improved.Values.Select(p => p.Work));

    /// <summary>What to draw for a clip on an audio row, or null while its file has not been read.</summary>
    public ClipSound? SoundOf(Track track, Clip clip)
    {
        if (_document.FindMedia(clip.MediaId) is not { HasAudio: true } media || !IsThere(media) || WaveformOf(media) is not { } original)
        {
            return null;
        }

        // The clip as it is played, which a transition may have stretched and faded.
        var played = PlayedClips.GetValueOrDefault(clip.Id);
        var levels = played is not null && played.Start <= clip.Start && played.Start + played.Duration >= clip.End
            ? played
            : new AudioClip(clip.Id, media.Path, clip.Start, clip.SourceIn, clip.Duration, clip.Volume, clip.FadeIn, clip.FadeOut);
        // Mute and solo only: the other rows silenced while recording will be heard again.
        var isSilenced = track.IsMuted || (!track.IsSolo && Tracks.Any(t => t.Kind == TrackKind.Audio && t.IsSolo));
        return new ClipSound(
            original, ImprovedOf(track, media.Path, original), levels, track.Volume, isSilenced,
            HearOriginal && EnhanceTrack == track);
    }

    private Dictionary<Guid, AudioClip> PlayedClips
    {
        get
        {
            var timeline = AudioTimeline;
            if (_playedClips.Timeline != timeline)
            {
                _playedClips = (timeline, timeline.Tracks.SelectMany(t => t.Clips).ToDictionary(c => c.Id));
            }

            return _playedClips.ById;
        }
    }

    /// <summary>Whether the file is where it should be. Asked for every clip that is drawn, so the disk is only asked now and then.</summary>
    public bool IsThere(MediaReference media)
    {
        var now = Environment.TickCount64;
        if (!_existence.TryGetValue(media.Path, out var known) || now - known.At > ExistenceMilliseconds)
        {
            _existence[media.Path] = known = (media.Exists, now);
        }

        return known.Exists;
    }

    /// <summary>What to say when something is going to sound distorted, or an empty string.</summary>
    public string DistortionWarning => _distortionWarning ??= WorstDistortion() switch
    {
        Distortion.TooLoud => Loc["Sound_TooLoud"],
        Distortion.InTheRecording => Loc["Sound_RecordedTooLoud"],
        _ => string.Empty,
    };

    private Distortion WorstDistortion()
    {
        var worst = Distortion.None;
        foreach (var track in Tracks.Where(t => t.Kind == TrackKind.Audio))
        {
            foreach (var clip in track.Clips)
            {
                var found = SoundOf(track, clip)?.Worst() ?? Distortion.None;
                worst = found > worst ? found : worst;
            }
        }

        return worst;
    }

    /// <summary>The drawing changed without the timeline changing: redraw and reword.</summary>
    private void RaiseSoundDrawing()
    {
        TimelineChanged?.Invoke(this, EventArgs.Empty);
        RaiseHints();
    }

    private Waveform? ImprovedOf(Track track, string path, Waveform original)
    {
        if (!track.Enhancement.IsActive || _profiles.GetValueOrDefault(path) is not { } profile)
        {
            return null;
        }

        var key = (track.Id, path);
        if (!_improved.TryGetValue(key, out var peaks) || peaks.Peaks.BucketCount != original.BucketCount)
        {
            _improved[key] = peaks = new ImprovedPeaks(EnhancedWaveform.Copy(original));
        }

        if (peaks.Wanted?.Settings != track.Enhancement)
        {
            peaks.Wanted = new AudioProcessing(track.Enhancement, profile);
            (peaks.FirstShown, peaks.EndShown) = ShownBuckets(track, path, original);
            if (!peaks.IsRunning)
            {
                peaks.IsRunning = true;
                peaks.Work = DrawAsync(path, peaks);
            }
        }

        return peaks.Peaks;
    }

    /// <summary>The part of a file that is on screen, which is drawn first.</summary>
    private (int First, int End) ShownBuckets(Track track, string path, Waveform waveform)
    {
        var from = Viewport.ToTime(0);
        var to = Viewport.ToTime(Viewport.Width);
        var (first, end) = (waveform.BucketCount, 0);
        foreach (var clip in track.Clips)
        {
            if (clip.End > from && clip.Start < to && _document.FindMedia(clip.MediaId)?.Path == path)
            {
                first = Math.Min(first, waveform.BucketAt(clip.SourceIn + MediaTime.Max(MediaTime.Zero, from - clip.Start)));
                end = Math.Max(end, waveform.BucketAt(clip.SourceIn + MediaTime.Min(clip.Duration, to - clip.Start)) + 1);
            }
        }

        return first < end ? (first, end) : (0, waveform.BucketCount);
    }

    /// <summary>
    /// Runs on its own low priority thread until the drawing matches the latest settings. While a control is dragged the
    /// part on screen is always finished, and only the rest is abandoned for the newer value.
    /// </summary>
    private async Task DrawAsync(string path, ImprovedPeaks peaks)
    {
        try
        {
            var drawn = await _services.Media.ImprovedDrawings.RunAsync(() => Draw(path, peaks), _whileOpen);
            PostToUi(() => Finished(path, peaks, drawn));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error($"Drawing the improved sound of {path}", ex);
            PostToUi(() => peaks.IsRunning = false);
        }
    }

    private AudioProcessing Draw(string path, ImprovedPeaks peaks)
    {
        AudioProcessing wanted;
        do
        {
            wanted = peaks.Wanted!;
            Stretch(peaks.FirstShown, peaks.EndShown, () => true);
            Stretch(0, peaks.FirstShown, () => peaks.Wanted == wanted);
            Stretch(peaks.EndShown, peaks.Peaks.BucketCount, () => peaks.Wanted == wanted);
        }
        while (peaks.Wanted != wanted);

        void Stretch(int first, int end, Func<bool> goOn)
        {
            if (first < end && goOn())
            {
                using var source = _services.Media.Backend.OpenAudio(path);
                EnhancedWaveform.Render(source, wanted, peaks.Peaks, first, end, () =>
                {
                    PostToUi(RaiseSoundDrawing);
                    return goOn();
                }, _whileOpen);
            }
        }

        return wanted;
    }

    // On the UI thread, where settings are changed: one that arrived while the thread was ending starts it again.
    private void Finished(string path, ImprovedPeaks peaks, AudioProcessing drawn)
    {
        peaks.IsRunning = false;
        if (peaks.Wanted != drawn)
        {
            peaks.IsRunning = true;
            peaks.Work = DrawAsync(path, peaks);
        }

        RaiseSoundDrawing();
    }

    private sealed class ImprovedPeaks(Waveform peaks)
    {
        private volatile AudioProcessing? _wanted;

        public Waveform Peaks => peaks;

        public AudioProcessing? Wanted
        {
            get => _wanted;
            set => _wanted = value;
        }

        public int FirstShown { get; set; }

        public int EndShown { get; set; }

        public bool IsRunning { get; set; }

        public Task Work { get; set; } = Task.CompletedTask;
    }
}
