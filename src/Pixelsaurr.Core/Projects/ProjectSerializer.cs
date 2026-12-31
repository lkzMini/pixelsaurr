using System.IO.Compression;
using System.Text.Json;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;
using Pixelsaurr.Core.Timeline;
using Pixelsaurr.Core.Vector;

namespace Pixelsaurr.Core.Projects;

/// <summary>
/// Reads and writes .pixelsaurr files, and the .lienzo ones from before the app changed its name: a zip with a versioned manifest.json, raster layers as PNG,
/// and embedded voice-over recordings. External video/audio is referenced by path, never copied.
/// </summary>
public sealed class ProjectSerializer(IRasterCodec codec, string appVersion)
{
    /// <summary>Captures the document state. Call on the thread that owns the document.</summary>
    public static ProjectSnapshot CreateSnapshot(Document document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var layerImages = new Dictionary<string, PixelBuffer>();
        var embedded = new Dictionary<string, string>();
        var raw = new Dictionary<string, byte[]>();
        var id = document.Id;
        var kind = document.Kind;
        var title = document.Title;

        Func<string?, ProjectManifest> build = document switch
        {
            RasterDocument raster => CaptureRaster(raster, layerImages),
            VectorDocument vector => CaptureVector(vector, raw),
            VideoDocument video => CaptureVideo(video, embedded),
            _ => throw new NotSupportedException(document.GetType().Name),
        };

        return new ProjectSnapshot(id, kind, title, document.History.Version, build, layerImages, embedded, raw);

        ProjectManifest Manifest(RasterContent? r = null, VectorContent? v = null, VideoContent? video = null) =>
            new(ProjectFormat.FormatName, ProjectFormat.VersionWithoutTitles, string.Empty, DateTimeOffset.UtcNow, kind, id, title, r, v, video);

        Func<string?, ProjectManifest> CaptureRaster(RasterDocument raster, Dictionary<string, PixelBuffer> images)
        {
            var layers = raster.Layers.Select(layer =>
            {
                var entry = $"{ProjectFormat.LayersFolder}{layer.Id:N}.png";
                images[entry] = layer.Pixels.Clone();
                var outside = layer.Outside.Select((piece, i) =>
                {
                    var name = $"{ProjectFormat.LayersFolder}{layer.Id:N}-outside{i + 1}.png";
                    images[name] = piece.Pixels;
                    return new LayerPieceEntry(name, piece.X, piece.Y, Mask(piece.Mask, $"{layer.Id:N}-outside{i + 1}"));
                }).ToList();
                return new RasterLayerEntry(layer.Id, layer.Name, layer.IsVisible, layer.IsLocked, layer.Opacity, layer.BlendMode, entry, outside.Count > 0 ? outside : null,
                    Mask(layer.Mask, $"{layer.Id:N}"), !layer.IsMaskOn, layer.Effects, Source(layer), MaskSource(layer));
            }).ToList();
            var arrangement = raster.Tree.Any(n => n.IsFolder) ? raster.Tree.Select(Node).ToList() : null;
            var content = new RasterContent(raster.Width, raster.Height, layers, raster.Metadata?.Exif, raster.Metadata?.Xmp, arrangement);
            return _ => Manifest(r: content);

            RasterNodeEntry Node(LayerNode node) => node.Item is RasterFolder folder
                ? new RasterNodeEntry(folder.Id,
                    new RasterFolderEntry(folder.Name, folder.IsVisible, folder.IsLocked, folder.Opacity, folder.BlendMode, folder.IsCollapsed, Mask(folder.Mask, $"{folder.Id:N}"), !folder.IsMaskOn,
                        folder.Mask is { Around: 0 }, MaskSource(folder)),
                    node.Children.Select(Node).ToList())
                : new RasterNodeEntry(node.Item.Id);

            LayerSourceEntry? Source(RasterLayer layer)
            {
                if (layer.Source is not { } source)
                {
                    return null;
                }

                var name = $"{ProjectFormat.LayersFolder}{layer.Id:N}-source.png";
                images[name] = source.Pixels.Clone();
                return new LayerSourceEntry(name, source.Bounds, source.Place);
            }

            MaskSourceEntry? MaskSource(RasterItem item) =>
                item.MaskSource is { } source ? new MaskSourceEntry(Mask(source.Mask, $"{item.Id:N}-source")!, source.Place, source.Mask.Around == 0) : null;

            string? Mask(LayerMask? mask, string name)
            {
                if (mask is null)
                {
                    return null;
                }

                images[$"{ProjectFormat.LayersFolder}{name}-mask.png"] = mask.ToPixels();
                return $"{ProjectFormat.LayersFolder}{name}-mask.png";
            }
        }

        Func<string?, ProjectManifest> CaptureVector(VectorDocument vector, Dictionary<string, byte[]> files)
        {
            var used = vector.AllNodes().OfType<VectorShape>().Select(s => s.Geometry).OfType<ImageGeometry>().Select(g => g.ImageId).ToHashSet();
            var images = new Dictionary<string, string>();
            foreach (var (imageId, bytes) in vector.Images.Where(i => used.Contains(i.Key)))
            {
                var entry = ProjectFormat.ImagesFolder + imageId;
                images[imageId] = entry;
                files[entry] = bytes;
            }

            var content = new VectorContent(vector.Artboard, vector.Layers.Select(ToEntry).ToList(), images.Count > 0 ? images : null);
            return _ => Manifest(v: content);
        }

        Func<string?, ProjectManifest> CaptureVideo(VideoDocument video, Dictionary<string, string> files)
        {
            // A title whose clips were all deleted is left out: it would only keep earlier versions from opening the file.
            var titled = video.Tracks.SelectMany(t => t.Clips).Where(c => c.Title is not null).Select(c => c.MediaId).ToHashSet();
            var media = video.Media.Where(m => m.Kind != MediaKind.Title || titled.Contains(m.Id))
                .Select(m => (m.Id, m.Kind, m.Path, m.IsEmbedded, m.Properties)).ToList();
            foreach (var item in media.Where(m => m.IsEmbedded))
            {
                files[EmbeddedEntryName(item.Id, item.Path)] = item.Path;
            }

            var tracks = video.Tracks.Select(t => new TrackEntry(
                t.Id, t.Kind, t.Name, t.IsMuted, t.IsSolo, t.Volume,
                t.Clips.Select(c => new ClipEntry(
                    c.Id, c.MediaId, c.Start.Ticks, c.SourceIn.Ticks, c.Duration.Ticks, c.Volume, c.FadeIn.Ticks, c.FadeOut.Ticks, c.LinkedClipId,
                    ToEntry(c.TransitionIn), ToEntry(c.TransitionOut), ToEntry(c.Title), c.Speed == 1 ? null : c.Speed, c.Color, c.Frozen ? true : null)).ToList(),
                t.Enhancement == AudioEnhancement.Off ? null : t.Enhancement,
                t.Ducks ? t.DuckDecibels : null,
                t.IsSubtitles ? true : null)).ToList();
            var markers = video.Markers.IsEmpty ? null : video.Markers.Select(m => new MarkerEntry(m.Time.Ticks, m.Name)).ToList();
            var usesNewer = markers is not null || video.Tracks.Any(t => t.Ducks || t.IsSubtitles || t.Clips.Any(c => c.Speed != 1 || c.Color is not null || c.Frozen));
            var settings = video.Settings;
            var voiceTrack = video.VoiceTrackId;
            var settingsEntry = new VideoSettingsEntry(
                settings.Width, settings.Height, new FrameRateEntry(settings.FrameRate.Numerator, settings.FrameRate.Denominator), null, settings.SampleRate);

            return projectFolder => Manifest(video: new VideoContent(
                settingsEntry,
                media.Select(m => m.Kind == MediaKind.Title
                    ? new MediaEntry(m.Id, m.Kind, null, null, null, null)
                    : m.IsEmbedded
                        ? new MediaEntry(m.Id, m.Kind, null, null, EmbeddedEntryName(m.Id, m.Path), ToEntry(m.Properties))
                        : new MediaEntry(m.Id, m.Kind, m.Path, projectFolder is null ? null : PortableRelativePath(projectFolder, m.Path), null, ToEntry(m.Properties))).ToList(),
                tracks,
                voiceTrack,
                markers)) with
            {
                FormatVersion = usesNewer ? ProjectFormat.CurrentVersion
                    : titled.Count > 0 ? ProjectFormat.VersionWithTitles : ProjectFormat.VersionWithoutTitles,
            };
        }
    }

    private static TransitionEntry? ToEntry(Transition? transition) =>
        transition is null ? null : new TransitionEntry(transition.Kind, transition.Duration.Ticks);

    private static Transition? FromEntry(TransitionEntry? entry) =>
        entry is { DurationTicks: > 0 } && Enum.IsDefined(entry.Kind) ? new Transition(entry.Kind, new MediaTime(entry.DurationTicks)) : null;

    private static TitleEntry? ToEntry(TitleSettings? title) => title is null
        ? null
        : new TitleEntry(
            title.Text, title.FontFamily, title.FontSize, title.Color,
            title.Shadow, title.ShadowColor, title.Border, title.BorderColor, title.BorderWidth, title.X, title.Y);

    private static TitleSettings? FromEntry(TitleEntry? entry) => entry is null
        ? null
        : new TitleSettings
        {
            Text = entry.Text,
            FontFamily = entry.FontFamily,
            FontSize = entry.FontSize,
            Color = entry.Color,
            Shadow = entry.Shadow,
            ShadowColor = entry.ShadowColor,
            Border = entry.Border,
            BorderColor = entry.BorderColor,
            BorderWidth = entry.BorderWidth,
            X = entry.X,
            Y = entry.Y,
        };

    /// <summary>Writes atomically: a temporary file next to <paramref name="path"/> replaces it only when complete.</summary>
    public async Task SaveAsync(ProjectSnapshot snapshot, string path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await Task.Run(
                () =>
                {
                    using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
                    var format = ProjectFormat.IsLienzoFile(fullPath) ? ProjectFormat.LienzoFormatName : ProjectFormat.FormatName;
                    Write(snapshot, stream, directory, format, cancellationToken);
                    stream.Flush(flushToDisk: true);
                },
                cancellationToken).ConfigureAwait(false);
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <param name="projectFolder">Folder of the destination file, for relative media paths; null if unknown.</param>
    public void Write(ProjectSnapshot snapshot, Stream destination, string? projectFolder, string formatName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);

        var manifest = snapshot.BuildManifest(projectFolder) with { AppVersion = appVersion, Format = formatName };
        var manifestEntry = zip.CreateEntry(ProjectFormat.ManifestEntry, CompressionLevel.Optimal);
        using (var stream = manifestEntry.Open())
        {
            JsonSerializer.Serialize(stream, manifest, ProjectJsonContext.Default.ProjectManifest);
        }

        foreach (var (name, pixels) in snapshot.LayerImages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var png = codec.EncodePng(pixels);
            using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            stream.Write(png);
        }

        foreach (var (name, bytes) in snapshot.RawFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
            stream.Write(bytes);
        }

        foreach (var (name, sourcePath) in snapshot.EmbeddedFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            zip.CreateEntryFromFile(sourcePath, name, CompressionLevel.Fastest);
        }
    }

    /// <param name="embeddedMediaFolder">Where embedded recordings are extracted while the project is open.</param>
    /// <exception cref="ProjectFormatException">The file is not a valid project.</exception>
    public Document Load(string path, string embeddedMediaFolder)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var document = Load(stream, Path.GetDirectoryName(Path.GetFullPath(path)), embeddedMediaFolder);
        document.MarkSaved(Path.GetFullPath(path));
        return document;
    }

    /// <exception cref="ProjectFormatException">The data is not a valid project.</exception>
    public Document Load(Stream source, string? projectFolder, string embeddedMediaFolder)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException ex)
        {
            throw new ProjectFormatException(ProjectError.NotAProject, "not a zip archive", ex);
        }

        using (zip)
        {
            var manifest = ReadManifest(zip);
            return manifest.Kind switch
            {
                DocumentKind.Raster => LoadRaster(zip, manifest),
                DocumentKind.Vector => LoadVector(zip, manifest),
                DocumentKind.Video => LoadVideo(zip, manifest, projectFolder, embeddedMediaFolder),
                _ => throw new ProjectFormatException(ProjectError.CorruptManifest, $"unknown kind {manifest.Kind}"),
            };
        }
    }

    private static ProjectManifest ReadManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(ProjectFormat.ManifestEntry)
            ?? throw new ProjectFormatException(ProjectError.NotAProject, $"{ProjectFormat.ManifestEntry} missing");

        byte[] json;
        using (var stream = entry.Open())
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            json = buffer.ToArray();
        }

        try
        {
            var header = JsonSerializer.Deserialize(json, ProjectJsonContext.Default.ManifestHeader);
            if (!ProjectFormat.IsKnownFormat(header?.Format))
            {
                throw new ProjectFormatException(ProjectError.NotAProject, $"format is '{header?.Format}'");
            }

            if (header!.FormatVersion > ProjectFormat.CurrentVersion)
            {
                throw new ProjectFormatException(
                    ProjectError.UnsupportedVersion,
                    $"file format version {header.FormatVersion}, this version of Pixelsaurr reads up to {ProjectFormat.CurrentVersion}");
            }

            return JsonSerializer.Deserialize(json, ProjectJsonContext.Default.ProjectManifest)
                ?? throw new ProjectFormatException(ProjectError.CorruptManifest, "empty manifest");
        }
        catch (JsonException ex)
        {
            throw new ProjectFormatException(ProjectError.CorruptManifest, ex.Message, ex);
        }
    }

    private RasterDocument LoadRaster(ZipArchive zip, ProjectManifest manifest)
    {
        var content = manifest.Raster ?? throw new ProjectFormatException(ProjectError.CorruptManifest, "raster content missing");
        var metadata = new ImageMetadata(content.Exif, content.Xmp);
        var document = new RasterDocument(manifest.Title, content.Width, content.Height)
        {
            Id = manifest.Id,
            Metadata = metadata.IsEmpty ? null : metadata,
        };
        var layers = content.Layers.Select(entry =>
        {
            var pixels = DecodeLayer(zip, entry.Image);
            var layer = new RasterLayer(entry.Name, pixels)
            {
                Id = entry.Id,
                IsVisible = entry.Visible,
                IsLocked = entry.Locked,
                Opacity = entry.Opacity,
                BlendMode = entry.BlendMode,
                Outside = [.. (entry.Outside ?? []).Select(p => new LayerPiece(DecodeLayer(zip, p.Image), p.X, p.Y)).Select((p, i) => p with { Mask = DecodeMask(zip, entry.Outside![i].Mask, p.Pixels.Width, p.Pixels.Height) })],
                Mask = DecodeMask(zip, entry.Mask, pixels.Width, pixels.Height),
                IsMaskOn = !entry.MaskOff,
                Effects = entry.Effects?.Scale(1),
            };
            if (entry.Source is { } source)
            {
                var original = DecodeLayer(zip, source.Image);
                var whole = new PixelRect(0, 0, original.Width, original.Height);
                layer.Source = new LayerSource(original, source.Bounds.Intersect(whole) is { IsEmpty: false } part ? part : whole, source.Place).At(source.Place, layer);
            }

            layer.MaskSource = LoadMaskSource(zip, entry.MaskSource, layer.Mask);
            return layer;
        }).ToList();

        // Each layer goes once: where the arrangement says or, if it is not there, on top.
        var waiting = layers.ToHashSet();
        var folders = new HashSet<Guid>();
        var tree = Arrange(content.Arrangement ?? []);
        document.Arrange([.. tree, .. layers.Where(waiting.Contains).Select(l => new LayerNode(l))], content.Width, content.Height);
        return document;

        List<LayerNode> Arrange(List<RasterNodeEntry> nodes) => [.. nodes.Select(node =>
        {
            if (node.Folder is null)
            {
                var layer = waiting.FirstOrDefault(l => l.Id == node.Id);
                return layer is not null && waiting.Remove(layer) ? new LayerNode(layer) : null;
            }

            if (!folders.Add(node.Id))
            {
                throw new ProjectFormatException(ProjectError.CorruptManifest, $"folder {node.Id} is twice");
            }

            var folder = new RasterFolder(node.Folder.Name)
            {
                Id = node.Id,
                IsVisible = node.Folder.Visible,
                IsLocked = node.Folder.Locked,
                Opacity = Math.Clamp(node.Folder.Opacity, 0, 1),
                BlendMode = node.Folder.BlendMode,
                IsCollapsed = node.Folder.Collapsed,
                Mask = DecodeMask(zip, node.Folder.Mask, content.Width, content.Height, node.Folder.HidesAround),
                IsMaskOn = !node.Folder.MaskOff,
            };
            folder.MaskSource = LoadMaskSource(zip, node.Folder.MaskSource, folder.Mask);
            return new LayerNode(folder, Arrange(node.Children ?? []));
        }).OfType<LayerNode>()];
    }

    private MaskSource? LoadMaskSource(ZipArchive zip, MaskSourceEntry? entry, LayerMask? shown) => entry is null || shown is null
        ? null
        : new MaskSource(LayerMask.FromPixels(DecodeLayer(zip, entry.Mask), HideAround(entry.HidesAround)), entry.Place).At(entry.Place, shown);

    private static byte HideAround(bool hides) => hides ? (byte)0 : (byte)255;

    private LayerMask? DecodeMask(ZipArchive zip, string? entryName, int width, int height, bool hidesAround = false)
    {
        if (entryName is null)
        {
            return null;
        }

        var pixels = DecodeLayer(zip, entryName);
        return (pixels.Width, pixels.Height) == (width, height)
            ? LayerMask.FromPixels(pixels, HideAround(hidesAround))
            : throw new ProjectFormatException(ProjectError.CorruptResource, entryName);
    }

    private PixelBuffer DecodeLayer(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName) ?? throw new ProjectFormatException(ProjectError.MissingResource, entryName);
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        try
        {
            return codec.DecodePng(buffer.ToArray());
        }
        catch (InvalidDataException ex)
        {
            throw new ProjectFormatException(ProjectError.CorruptResource, entryName, ex);
        }
    }

    private static VectorDocument LoadVector(ZipArchive zip, ProjectManifest manifest)
    {
        var content = manifest.Vector ?? throw new ProjectFormatException(ProjectError.CorruptManifest, "vector content missing");
        var document = new VectorDocument(manifest.Title, content.Artboard) { Id = manifest.Id };
        try
        {
            foreach (var layer in content.Layers)
            {
                document.Layers.Add(FromEntry(layer) as VectorGroup
                    ?? throw new ProjectFormatException(ProjectError.CorruptManifest, "a top-level vector node is not a layer"));
            }

            foreach (var (imageId, entryName) in content.Images ?? [])
            {
                var entry = zip.GetEntry(entryName) ?? throw new ProjectFormatException(ProjectError.CorruptResource, entryName);
                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                document.Images[imageId] = memory.ToArray();
            }
        }
        catch (FormatException ex)
        {
            throw new ProjectFormatException(ProjectError.CorruptManifest, ex.Message, ex);
        }

        return document;
    }

    private static VideoDocument LoadVideo(ZipArchive zip, ProjectManifest manifest, string? projectFolder, string embeddedMediaFolder)
    {
        var content = manifest.Video ?? throw new ProjectFormatException(ProjectError.CorruptManifest, "video content missing");
        var stored = content.Settings;
        var frameRate = stored.FrameRate is { } rate && rate.Num > 0 && rate.Den > 0
            ? new FrameRate(rate.Num, rate.Den)
            : FrameRate.FromDouble(stored.FramesPerSecond is > 0 ? stored.FramesPerSecond.Value : 30);
        var document = new VideoDocument(manifest.Title, new VideoSettings(stored.Width, stored.Height, frameRate, stored.SampleRate))
        {
            Id = manifest.Id,
            VoiceTrackId = content.VoiceTrackId,
        };

        foreach (var media in content.Media)
        {
            var properties = FromEntry(media.Properties);
            document.Media.Add(media.Kind == MediaKind.Title
                ? new MediaReference(MediaKind.Title, string.Empty) { Id = media.Id }
                : media.Entry is { } entryName
                    ? new MediaReference(media.Kind, ExtractEmbedded(zip, entryName, embeddedMediaFolder), isEmbedded: true, properties) { Id = media.Id }
                    : new MediaReference(media.Kind, ResolveExternalPath(media, projectFolder), properties: properties) { Id = media.Id });
        }

        foreach (var trackEntry in content.Tracks)
        {
            var track = new Track(trackEntry.Kind, trackEntry.Name)
            {
                Id = trackEntry.Id,
                IsSubtitles = trackEntry.Subtitles == true,
                IsMuted = trackEntry.Muted,
                IsSolo = trackEntry.Solo,
                Volume = trackEntry.Volume,
                Enhancement = trackEntry.Enhancement?.Clamped() ?? AudioEnhancement.Off,
                Ducks = trackEntry.DuckDecibels is not null,
                DuckDecibels = Math.Clamp(trackEntry.DuckDecibels ?? Track.DefaultDuckDecibels, Track.MinDuckDecibels, Track.MaxDuckDecibels),
            };
            track.Clips =
            [
                .. trackEntry.Clips.Where(c => c.DurationTicks > 0).OrderBy(c => c.StartTicks).Select(c => new Clip(
                    c.Id, c.MediaId, new MediaTime(c.StartTicks), new MediaTime(c.SourceInTicks), new MediaTime(c.DurationTicks))
                {
                    Volume = c.Volume,
                    FadeIn = new MediaTime(c.FadeInTicks),
                    FadeOut = new MediaTime(c.FadeOutTicks),
                    LinkedClipId = c.LinkedClipId,
                    Speed = Math.Clamp(c.Speed ?? 1, Clip.MinSpeed, Clip.MaxSpeed),
                    Color = c.Color?.Clamped(),
                    Frozen = c.Frozen == true,
                    TransitionIn = FromEntry(c.TransitionIn),
                    TransitionOut = FromEntry(c.TransitionOut),
                    Title = FromEntry(c.Title),
                }),
            ];

            document.Tracks.Add(track);
        }

        document.Markers = [.. (content.Markers ?? []).Select(m => new Marker(new MediaTime(m.Ticks), m.Name)).OrderBy(m => m.Time)];
        return document;
    }

    private static MediaPropertiesEntry? ToEntry(MediaProperties? p) => p is null
        ? null
        : new MediaPropertiesEntry(
            p.Duration.Ticks,
            p.Container,
            p.Video is { } v ? new VideoPropertiesEntry(v.Codec, v.Width, v.Height, new FrameRateEntry(v.FrameRate.Numerator, v.FrameRate.Denominator)) : null,
            p.Audio);

    private static MediaProperties? FromEntry(MediaPropertiesEntry? e) => e is null
        ? null
        : new MediaProperties(
            new MediaTime(e.DurationTicks),
            e.Container,
            e.Video is { } v ? new VideoStreamProperties(v.Codec, v.Width, v.Height, new FrameRate(v.FrameRate.Num, v.FrameRate.Den)) : null,
            e.Audio);

    /// <summary>Prefers the absolute path; falls back to the relative one when the project and its media were moved together.</summary>
    private static string ResolveExternalPath(MediaEntry media, string? projectFolder)
    {
        var absolute = media.Path ?? string.Empty;
        if (File.Exists(absolute) || media.RelativePath is null || projectFolder is null)
        {
            return absolute;
        }

        // Projects saved on Windows before this was written with "/" have "\".
        var relative = Path.GetFullPath(Path.Combine(projectFolder, media.RelativePath.Replace('\\', '/')));
        return File.Exists(relative) ? relative : absolute;
    }

    /// <summary>The path from the project to its media, with "/" so that it can be opened on the other system.</summary>
    private static string PortableRelativePath(string projectFolder, string path) =>
        Path.GetRelativePath(projectFolder, path).Replace(Path.DirectorySeparatorChar, '/');

    private static string ExtractEmbedded(ZipArchive zip, string entryName, string folder)
    {
        var entry = zip.GetEntry(entryName) ?? throw new ProjectFormatException(ProjectError.MissingResource, entryName);
        Directory.CreateDirectory(folder);
        var destination = Path.Combine(folder, Path.GetFileName(entryName));
        entry.ExtractToFile(destination, overwrite: true);
        return destination;
    }

    private static string EmbeddedEntryName(Guid id, string sourcePath) =>
        $"{ProjectFormat.MediaFolder}{id:N}{Path.GetExtension(sourcePath)}";

    private static VectorNodeEntry ToEntry(VectorNode node)
    {
        Matrix2D? transform = node.Transform.IsIdentity ? null : node.Transform;
        return node switch
        {
            VectorGroup g => new VectorGroupEntry(g.Id, g.Name, g.IsVisible, g.IsLocked, g.Opacity, transform, g.Children.Select(ToEntry).ToList()),
            VectorShape s => new VectorObjectEntry(s.Id, s.Name, s.IsVisible, s.IsLocked, s.Opacity, transform, s.Geometry, s.Style),
            _ => throw new NotSupportedException(node.GetType().Name),
        };
    }

    private static VectorNode FromEntry(VectorNodeEntry entry)
    {
        VectorNode node;
        switch (entry)
        {
            case VectorGroupEntry g:
                var group = new VectorGroup(g.Name) { Id = g.Id };
                foreach (var child in g.Children ?? [])
                {
                    group.Children.Add(FromEntry(child));
                }

                node = group;
                break;
            case VectorObjectEntry o when o.Geometry is not null && o.Style is not null:
                node = new VectorShape(o.Name, o.Geometry, o.Style) { Id = o.Id };
                break;
            default:
                throw new ProjectFormatException(ProjectError.CorruptManifest, $"unknown vector node {entry.GetType().Name}");
        }

        node.IsVisible = entry.Visible;
        node.IsLocked = entry.Locked;
        node.Opacity = entry.Opacity;
        node.Transform = entry.Transform ?? Matrix2D.Identity;
        return node;
    }
}
