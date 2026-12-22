namespace Pixelsaurr.Imaging;

public enum ImageError
{
    FileNotFound,
    UnsupportedFormat,
    /// <summary>The format is known but the decoder/encoder (a Magick "delegate") is not available.</summary>
    MissingDelegate,
    Corrupt,
    TooLarge,
    ReadFailed,
    WriteFailed,
}

public sealed class ImageException : Exception
{
    public ImageException(ImageError error, string? detail = null, Exception? inner = null)
        : base(detail ?? error.ToString(), inner)
    {
        Error = error;
        Detail = detail;
    }

    public ImageException()
        : this(ImageError.ReadFailed)
    {
    }

    public ImageException(string message)
        : this(ImageError.ReadFailed, message)
    {
    }

    public ImageException(string message, Exception innerException)
        : this(ImageError.ReadFailed, message, innerException)
    {
    }

    public ImageError Error { get; }

    public string? Detail { get; }
}

public enum ImportWarning
{
    /// <summary>Animated GIF/WebP or multi-page TIFF: only the first frame was opened.</summary>
    FirstFrameOnly,
    /// <summary>PSD without readable layers: opened as one flattened layer.</summary>
    PsdFlattened,
    /// <summary>The file ends early (an interrupted copy or download): the missing part is blank.</summary>
    Truncated,
}
