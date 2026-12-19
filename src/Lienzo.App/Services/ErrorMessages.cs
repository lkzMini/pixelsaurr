using Lienzo.Core.Projects;
using Lienzo.Media;

namespace Lienzo.App.Services;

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
            MediaException { Error: MediaError.FileNotFound } => loc.Format("Error_FileNotFound", name),
            FileNotFoundException or DirectoryNotFoundException => loc.Format("Error_FileNotFound", path),
            UnauthorizedAccessException => loc.Format("Error_AccessDenied", path),
            IOException io => loc.Format("Error_Io", path, io.Message),
            _ => Unexpected(exception),
        };
    }

    public static string Unexpected(Exception exception) =>
        Localizer.Instance.Format("Error_Unexpected", Log.FilePath ?? "-", exception.Message);
}
