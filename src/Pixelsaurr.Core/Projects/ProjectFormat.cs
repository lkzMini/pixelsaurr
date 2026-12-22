namespace Pixelsaurr.Core.Projects;

public static class ProjectFormat
{
    public const string Extension = ".lienzo";
    public const string FormatName = "lienzo";
    /// <summary>2: vector scene with per-object transforms, parametric geometry, gradients and placed images.</summary>
    /// <summary>3: video timeline with exact integer ticks, rational frame rates and media properties (older video content is read, never written).</summary>
    public const int CurrentVersion = 3;
    public const string ManifestEntry = "manifest.json";
    public const string LayersFolder = "layers/";
    public const string MediaFolder = "media/";
    public const string ImagesFolder = "images/";
}
