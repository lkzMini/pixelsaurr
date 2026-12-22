namespace Pixelsaurr.Media.Playback;

/// <summary>Reads still images (any format the app can open) for the preview and thumbnails; implemented by the app with the imaging module.</summary>
public interface IStillImageLoader
{
    /// <summary>Decodes <paramref name="path"/> scaled to fit the box, with the image's original size.</summary>
    StillImage Load(string path, int maxWidth, int maxHeight);
}

public sealed record StillImage(VideoFrame Frame, int OriginalWidth, int OriginalHeight);
