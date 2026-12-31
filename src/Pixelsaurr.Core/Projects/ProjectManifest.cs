using System.Text.Json.Serialization;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Core.Projects;

/// <summary>
/// manifest.json of a .pixelsaurr file. These DTOs are the on-disk contract: change them only together with
/// <see cref="ProjectFormat.CurrentVersion"/> and a migration in <see cref="ProjectSerializer"/>.
/// </summary>
internal sealed record ProjectManifest(
    string Format,
    int FormatVersion,
    string AppVersion,
    DateTimeOffset SavedAt,
    DocumentKind Kind,
    Guid Id,
    string Title,
    RasterContent? Raster = null,
    VectorContent? Vector = null,
    VideoContent? Video = null);

/// <param name="Exif">Source EXIF, base64 in JSON; optional (added in format 1 without a version bump: older readers ignore it).</param>
/// <param name="Arrangement">How layers and folders are arranged; absent when there are no folders. <paramref name="Layers"/> always has every layer
/// in order, so older versions of the app open the project without its folders.</param>
internal sealed record RasterContent(int Width, int Height, List<RasterLayerEntry> Layers, byte[]? Exif = null, byte[]? Xmp = null,
    List<RasterNodeEntry>? Arrangement = null);

/// <param name="Folder">What the folder is set to; null when it is the layer <paramref name="Id"/>.</param>
internal sealed record RasterNodeEntry(Guid Id, RasterFolderEntry? Folder = null, List<RasterNodeEntry>? Children = null);

internal sealed record RasterFolderEntry(string Name, bool Visible, bool Locked, double Opacity, BlendMode BlendMode, bool Collapsed = false,
    string? Mask = null, bool MaskOff = false, bool HidesAround = false, MaskSourceEntry? MaskSource = null);

/// <param name="Source">What the layer was before being scaled or turned. Older versions of the app ignore it, and go on from what is seen.</param>
/// <param name="Mask">What the layer hides, as a grey picture. Older versions of the app ignore it and show everything.</param>
internal sealed record RasterLayerEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity, BlendMode BlendMode, string Image,
    List<LayerPieceEntry>? Outside = null, string? Mask = null, bool MaskOff = false,
    LayerEffects? Effects = null, LayerSourceEntry? Source = null, MaskSourceEntry? MaskSource = null);

/// <param name="Place">Takes a point of the picture to the canvas.</param>
internal sealed record LayerSourceEntry(string Image, PixelRect Bounds, Matrix2D Place);

internal sealed record MaskSourceEntry(string Mask, Matrix2D Place, bool HidesAround = false);

/// <summary>What a layer has beyond the canvas. Projects from before 2026-12-22 do not have it, and older versions of the app ignore it.</summary>
internal sealed record LayerPieceEntry(string Image, int X, int Y, string? Mask = null);

/// <param name="Images">Image id → zip entry of placed raster images (format 2).</param>
internal sealed record VectorContent(Artboard Artboard, List<VectorNodeEntry> Layers, Dictionary<string, string>? Images = null);

/// <summary>Format 2 added <c>transform</c> (absent = identity) and the "object" entry with geometry and style.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(VectorGroupEntry), "group")]
[JsonDerivedType(typeof(VectorObjectEntry), "object")]
internal abstract record VectorNodeEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity, Matrix2D? Transform);

internal sealed record VectorGroupEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity, Matrix2D? Transform, List<VectorNodeEntry> Children)
    : VectorNodeEntry(Id, Name, Visible, Locked, Opacity, Transform);

internal sealed record VectorObjectEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity, Matrix2D? Transform, ShapeGeometry Geometry, ShapeStyle Style)
    : VectorNodeEntry(Id, Name, Visible, Locked, Opacity, Transform);

/// <param name="Settings">Format 3 writes <c>frameRate</c>; format 1-2 files only have <c>framesPerSecond</c>.</param>
internal sealed record VideoContent(VideoSettingsEntry Settings, List<MediaEntry> Media, List<TrackEntry> Tracks, Guid? VoiceTrackId = null,
    List<MarkerEntry>? Markers = null);

internal sealed record VideoSettingsEntry(int Width, int Height, FrameRateEntry? FrameRate, double? FramesPerSecond, int SampleRate = 48000);

internal sealed record FrameRateEntry(int Num, int Den);

/// <param name="Path">Absolute path of external media.</param>
/// <param name="RelativePath">Path relative to the .pixelsaurr file's folder, tried when <paramref name="Path"/> is missing.</param>
/// <param name="Entry">Zip entry of embedded media (voice-over recordings).</param>
/// <param name="Properties">Technical data kept so the library shows it while the file is missing (format 3).</param>
internal sealed record MediaEntry(Guid Id, MediaKind Kind, string? Path, string? RelativePath, string? Entry, MediaPropertiesEntry? Properties = null);

internal sealed record MediaPropertiesEntry(long DurationTicks, string Container, VideoPropertiesEntry? Video, AudioStreamProperties? Audio);

internal sealed record VideoPropertiesEntry(string Codec, int Width, int Height, FrameRateEntry FrameRate);

internal sealed record TrackEntry(
    Guid Id, TrackKind Kind, string Name, bool Muted, bool Solo, double Volume, List<ClipEntry> Clips, AudioEnhancement? Enhancement = null, double? DuckDecibels = null, bool? Subtitles = null);

/// <summary>Times are ticks (<see cref="Timeline.MediaTime"/>). Format 1-2 clips used other field names and have no ticks, so they read as empty and are dropped.</summary>
internal sealed record ClipEntry(
    Guid Id, Guid MediaId, long StartTicks, long SourceInTicks, long DurationTicks,
    double Volume, long FadeInTicks, long FadeOutTicks, Guid? LinkedClipId,
    TransitionEntry? TransitionIn = null, TransitionEntry? TransitionOut = null, TitleEntry? Title = null, double? Speed = null, ClipColor? Color = null, bool? Frozen = null);

internal sealed record MarkerEntry(long Ticks, string Name);

/// <summary>Optional in format 3: older readers ignore it.</summary>
internal sealed record TransitionEntry(TransitionKind Kind, long DurationTicks);

/// <summary>Format 4: the text and look of a title clip.</summary>
internal sealed record TitleEntry(
    string Text, string FontFamily, double FontSize, RgbaColor Color,
    bool Shadow, RgbaColor ShadowColor, bool Border, RgbaColor BorderColor, double BorderWidth, double X, double Y);

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProjectManifest))]
[JsonSerializable(typeof(ManifestHeader))]
internal sealed partial class ProjectJsonContext : JsonSerializerContext;

/// <summary>Read first, before the full manifest, so that newer formats fail with a clear version error.</summary>
internal sealed record ManifestHeader(string? Format, int FormatVersion);
