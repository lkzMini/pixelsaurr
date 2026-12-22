using Pixelsaurr.Core.Projects;
using Pixelsaurr.Imaging;
using Pixelsaurr.Media;
using Pixelsaurr.Media.Export;

namespace Pixelsaurr.App.Services;

/// <summary>Turns exceptions from Core/Media into localized, user-facing messages that say what is wrong.</summary>
public static class ErrorMessages
{
    public static string ForFile(Exception exception, string path)
    {
        var loc = Localizer.Instance;
        var name = Path.GetFileName(path);
        return exception switch
        {
            ProjectFormatException p => p.Error switch
            {
                ProjectError.NotAProject => loc.Format("Error_NotAProject", name),
                ProjectError.CorruptManifest => loc.Format("Error_CorruptManifest", name),
                ProjectError.UnsupportedVersion => loc.Format("Error_UnsupportedVersion", name),
                ProjectError.MissingResource => loc.Format("Error_MissingResource", name, p.Detail),
                _ => loc.Format("Error_CorruptResource", name, p.Detail),
            },
            ImageException i => i.Error switch
            {
                ImageError.FileNotFound => loc.Format("Error_FileNotFound", name),
                ImageError.UnsupportedFormat => loc.Format("Error_ImageUnsupported", name),
                ImageError.MissingDelegate => loc.Format("Error_ImageMissingDelegate", name, i.Detail),
                ImageError.Corrupt => loc.Format("Error_ImageCorrupt", name, i.Detail),
                ImageError.TooLarge => loc.Format("Error_ImageTooLarge", name, i.Detail, ImageImporter.MaxPixels / 1_000_000),
                ImageError.WriteFailed => loc.Format("Error_ImageWrite", name, i.Detail),
                _ => loc.Format("Error_ImageRead", name, i.Detail),
            },
            MediaException { Error: MediaError.FileNotFound } => loc.Format("Error_FileNotFound", name),
            FileNotFoundException or DirectoryNotFoundException => loc.Format("Error_FileNotFound", path),
            UnauthorizedAccessException => loc.Format("Error_AccessDenied", path),
            IOException io => loc.Format("Error_Io", path, io.Message),
            _ => Unexpected(exception),
        };
    }

    /// <summary>Why the video in <paramref name="path"/> could not be made.</summary>
    public static string ForExport(Exception exception, string path) => exception switch
    {
        ExportException { Error: ExportError.EncodingFailed or ExportError.EncoderMissing } e =>
            Localizer.Instance.Format("ExportError_" + e.Error, e.Detail),
        ExportException { Error: ExportError.DestinationInUse } => Localizer.Instance.Format("ExportError_DestinationInUse", Path.GetFileName(path)),
        ExportException e => Localizer.Instance["ExportError_" + e.Error],
        _ => ForFile(exception, path),
    };

    public static string Unexpected(Exception exception) =>
        Localizer.Instance.Format("Error_Unexpected", Log.FilePath ?? "-", exception.Message);
}
