namespace Pixelsaurr.Core.Projects;

public enum ProjectError
{
    /// <summary>Not a zip, or a zip without a Pixelsaurr manifest.</summary>
    NotAProject,
    CorruptManifest,
    /// <summary>Saved by a newer version of Pixelsaurr.</summary>
    UnsupportedVersion,
    MissingResource,
    CorruptResource,
}

/// <summary>A .pixelsaurr read failure with a code the UI turns into a localized message, plus technical detail for logs.</summary>
public sealed class ProjectFormatException : Exception
{
    public ProjectFormatException(ProjectError error, string detail, Exception? innerException = null)
        : base($"{error}: {detail}", innerException)
    {
        Error = error;
        Detail = detail;
    }

    public ProjectError Error { get; }

    public string Detail { get; }
}
