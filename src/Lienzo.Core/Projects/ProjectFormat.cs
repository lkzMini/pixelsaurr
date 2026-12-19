namespace Lienzo.Core.Projects;

public static class ProjectFormat
{
    public const string Extension = ".lienzo";
    public const string FormatName = "lienzo";
    /// <summary>2: vector scene with per-object transforms, parametric geometry, gradients and placed images.</summary>
    public const int CurrentVersion = 2;
    public const string ManifestEntry = "manifest.json";
    public const string LayersFolder = "layers/";
    public const string MediaFolder = "media/";
    public const string ImagesFolder = "images/";
}
