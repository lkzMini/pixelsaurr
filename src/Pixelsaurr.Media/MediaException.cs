namespace Pixelsaurr.Media;

public enum MediaError
{
    /// <summary>The decoding libraries are missing or have the wrong version.</summary>
    BackendUnavailable,
    FileNotFound,
    /// <summary>The container could not be opened or parsed.</summary>
    UnsupportedFormat,
    /// <summary>The stream codec has no decoder in the installed libraries.</summary>
    CodecNotFound,
    NoVideoStream,
    NoAudioStream,
    DecodeFailed,
}

/// <summary>A media failure with a code the UI turns into a localized message, plus technical detail for logs.</summary>
public sealed class MediaException : Exception
{
    public MediaException(MediaError error, string detail, Exception? innerException = null)
        : base($"{error}: {detail}", innerException)
    {
        Error = error;
        Detail = detail;
    }

    public MediaError Error { get; }

    public string Detail { get; }
}
