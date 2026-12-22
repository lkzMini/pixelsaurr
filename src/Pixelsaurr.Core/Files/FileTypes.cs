namespace Pixelsaurr.Core.Files;

public enum FileCategory
{
    Unknown,
    Project,
    RasterImage,
    VectorImage,
    Video,
    Audio,
}

/// <summary>Decides which editor opens a file (Open dialog, drag and drop, command line).</summary>
public static class FileTypes
{
    public static readonly IReadOnlyList<string> RasterExtensions =
    [
        ".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".tif", ".tiff", ".heic", ".heif", ".avif", ".ico", ".psd",
        ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf",
    ];

    public static readonly IReadOnlyList<string> VectorExtensions = [".svg"];

    public static readonly IReadOnlyList<string> VideoExtensions = [".mp4", ".mkv", ".webm", ".mov", ".avi", ".m4v"];

    public static readonly IReadOnlyList<string> AudioExtensions = [".mp3", ".wav", ".flac", ".ogg", ".m4a", ".opus", ".aac"];

    /// <summary>Whether a file and an extension are the same format under any of its spellings (.jpg and .jpeg, .tif and .tiff).</summary>
    public static bool AreSameFormat(string path, string extension)
    {
        static string Canonical(string e) => e.ToLowerInvariant() switch { ".jpeg" or ".jpe" => ".jpg", ".tiff" => ".tif", var other => other };
        return Canonical(Path.GetExtension(path)) == Canonical(extension);
    }

    public static FileCategory Classify(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            Projects.ProjectFormat.Extension or Projects.ProjectFormat.LienzoExtension => FileCategory.Project,
            _ when VectorExtensions.Contains(extension) => FileCategory.VectorImage,
            _ when RasterExtensions.Contains(extension) => FileCategory.RasterImage,
            _ when VideoExtensions.Contains(extension) => FileCategory.Video,
            _ when AudioExtensions.Contains(extension) => FileCategory.Audio,
            _ => FileCategory.Unknown,
        };
    }
}
