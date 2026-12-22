using System.Text.Json.Serialization;
using Pixelsaurr.Core.Files;

namespace Pixelsaurr.Core.Settings;

public enum AppTheme
{
    Dark,
    Light,
}

/// <summary>User preferences, persisted as JSON in <see cref="AppPaths.SettingsFile"/>.</summary>
public sealed class AppSettings
{
    public const int MaxRecentFiles = 10;
    public static readonly IReadOnlyList<string> SupportedLanguages = ["en", "es"];

    public string Language { get; set; } = "en";

    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>Null = detect automatically from PATH.</summary>
    public string? FfmpegPath { get; set; }

    /// <summary>Null = default per-platform cache folder.</summary>
    public string? CacheDirectory { get; set; }

    /// <summary>OpenAL device name; null = system default.</summary>
    public string? AudioOutputDevice { get; set; }

    /// <summary>OpenAL capture device name; null = system default.</summary>
    public string? AudioInputDevice { get; set; }

    /// <summary>Seconds counted down before a voice-over recording starts: 0, 3 or 5.</summary>
    public int RecordCountdownSeconds { get; set; } = 3;

    public bool RecordMutesOtherTracks { get; set; }

    /// <summary>Positive values move recordings earlier, to make up for the delay of the microphone and the speakers.</summary>
    public int RecordLatencyMilliseconds { get; set; }

    /// <summary>Volume applied to the microphone while recording; 100 leaves it as it comes.</summary>
    public int RecordInputGainPercent { get; set; } = 100;

    /// <summary>Try VAAPI to decode the video preview (falls back to software). Off by default: see docs/DECISIONS.md D-021.</summary>
    public bool PreviewHardwareDecoding { get; set; }

    /// <summary>Preview size divisor of the video viewer: 1 = full, 2 = half, 4 = quarter.</summary>
    public int PreviewResolutionDivisor { get; set; } = 2;

    public int UndoMaxSteps { get; set; } = 100;

    public int UndoMaxMemoryMegabytes { get; set; } = 1024;

    /// <summary>0 disables autosave.</summary>
    public int AutosaveIntervalSeconds { get; set; } = 60;

    /// <summary>The first-time guide was closed; it can be reopened from Help.</summary>
    public bool GuideSeen { get; set; }

    public List<string> RecentFiles { get; set; } = [];

    /// <summary>Where the main window was left; null until it is closed for the first time.</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>Panel → size the user gave it. The key names the editor and the panel.</summary>
    public Dictionary<string, double> PanelSizes { get; set; } = [];

    [JsonIgnore]
    public long UndoMaxBytes => UndoMaxMemoryMegabytes * 1024L * 1024L;

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.RecentFiles = [.. RecentFiles];
        copy.PanelSizes = new Dictionary<string, double>(PanelSizes);
        return copy;
    }

    /// <summary>Clamps out-of-range values (e.g. from a hand-edited file) to safe ones.</summary>
    public void Normalize()
    {
        if (!SupportedLanguages.Contains(Language))
        {
            Language = "en";
        }

        if (!Enum.IsDefined(Theme))
        {
            Theme = AppTheme.Dark;
        }

        PreviewResolutionDivisor = PreviewResolutionDivisor is 1 or 2 or 4 ? PreviewResolutionDivisor : 2;
        RecordCountdownSeconds = RecordCountdownSeconds is 0 or 3 or 5 ? RecordCountdownSeconds : 3;
        RecordLatencyMilliseconds = Math.Clamp(RecordLatencyMilliseconds, -500, 500);
        RecordInputGainPercent = Math.Clamp(RecordInputGainPercent, 0, 300);
        UndoMaxSteps = Math.Clamp(UndoMaxSteps, 1, 10_000);
        UndoMaxMemoryMegabytes = Math.Clamp(UndoMaxMemoryMegabytes, 16, 16_384);
        AutosaveIntervalSeconds = AutosaveIntervalSeconds <= 0 ? 0 : Math.Clamp(AutosaveIntervalSeconds, 15, 3600);
        Window = Window is { IsValid: true } ? Window : null;
        PanelSizes = (PanelSizes ?? []).Where(p => p.Value is > 0 and < 100_000).ToDictionary();
        FfmpegPath = string.IsNullOrWhiteSpace(FfmpegPath) ? null : FfmpegPath;
        CacheDirectory = string.IsNullOrWhiteSpace(CacheDirectory) ? null : CacheDirectory;
        RecentFiles = [.. (RecentFiles ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(FilePaths.Comparer).Take(MaxRecentFiles)];
    }

    public void AddRecentFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        RecentFiles.RemoveAll(p => FilePaths.AreSame(p, fullPath));
        RecentFiles.Insert(0, fullPath);
        if (RecentFiles.Count > MaxRecentFiles)
        {
            RecentFiles.RemoveRange(MaxRecentFiles, RecentFiles.Count - MaxRecentFiles);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
