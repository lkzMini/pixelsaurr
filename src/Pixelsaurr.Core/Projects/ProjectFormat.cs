namespace Pixelsaurr.Core.Projects;

public static class ProjectFormat
{
    public const string Extension = ".pixelsaurr";
    public const string FormatName = "pixelsaurr";

    /// <summary>
    /// Projects from when the app was called Lienzo. They open like any other, and one saved again in its own file
    /// stays the way that app wrote it (docs/DECISIONS.md D-050).
    /// </summary>
    public const string LienzoExtension = ".lienzo";
    public const string LienzoFormatName = "lienzo";

    /// <summary>
    /// 2: vector scene with per-object transforms, parametric geometry, gradients and placed images.
    /// 3: video timeline with exact integer ticks, rational frame rates and media properties (older video content is read, never written).
    /// 4: title clips. Only a project that has one is written as 4, so the others still open in earlier versions.
    /// 5: music that goes down under the voice, clips with another speed, color or a frozen frame, and markers. Earlier
    /// versions would play such a project differently, so they are told it is newer.
    /// </summary>
    public const int CurrentVersion = 5;

    /// <summary>What a project with titles and nothing newer is written as.</summary>
    public const int VersionWithTitles = 4;

    /// <summary>What a project without titles is written as.</summary>
    public const int VersionWithoutTitles = 3;
    public const string ManifestEntry = "manifest.json";
    public const string LayersFolder = "layers/";
    public const string MediaFolder = "media/";
    public const string ImagesFolder = "images/";

    public static IReadOnlyList<string> Extensions { get; } = [Extension, LienzoExtension];

    public static bool IsLienzoFile(string path) => Path.GetExtension(path).Equals(LienzoExtension, StringComparison.OrdinalIgnoreCase);

    public static bool IsKnownFormat(string? name) => name is FormatName or LienzoFormatName;
}
