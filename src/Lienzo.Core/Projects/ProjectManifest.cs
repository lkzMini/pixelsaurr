using System.Text.Json.Serialization;
using Lienzo.Core.Documents;

namespace Lienzo.Core.Projects;

/// <summary>
/// manifest.json of a .lienzo file. These DTOs are the on-disk contract: change them only together with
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
internal sealed record RasterContent(int Width, int Height, List<RasterLayerEntry> Layers, byte[]? Exif = null, byte[]? Xmp = null);

internal sealed record RasterLayerEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity, BlendMode BlendMode, string Image);

internal sealed record VectorContent(Artboard Artboard, List<VectorGroupEntry> Layers);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(VectorGroupEntry), "group")]
[JsonDerivedType(typeof(VectorShapeEntry), "shape")]
internal abstract record VectorNodeEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity);

internal sealed record VectorGroupEntry(Guid Id, string Name, bool Visible, bool Locked, double Opacity, List<VectorNodeEntry> Children)
    : VectorNodeEntry(Id, Name, Visible, Locked, Opacity);

internal sealed record VectorShapeEntry(
    Guid Id, string Name, bool Visible, bool Locked, double Opacity,
    string PathData, string? Fill, string? Stroke, double StrokeWidth)
    : VectorNodeEntry(Id, Name, Visible, Locked, Opacity);

internal sealed record VideoContent(VideoSettings Settings, List<MediaEntry> Media, List<TrackEntry> Tracks);

/// <param name="Path">Absolute path of external media.</param>
/// <param name="RelativePath">Path relative to the .lienzo file's folder, tried when <paramref name="Path"/> is missing.</param>
/// <param name="Entry">Zip entry of embedded media (voice-over recordings).</param>
internal sealed record MediaEntry(Guid Id, MediaKind Kind, string? Path, string? RelativePath, string? Entry);

internal sealed record TrackEntry(Guid Id, TrackKind Kind, string Name, bool Muted, bool Solo, double Volume, List<ClipEntry> Clips);

internal sealed record ClipEntry(
    Guid Id, Guid MediaId, TimeSpan TimelineStart, TimeSpan SourceIn, TimeSpan Duration,
    double Volume, TimeSpan FadeIn, TimeSpan FadeOut, Guid? LinkedClipId);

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
