using Avalonia.Media;

namespace Pixelsaurr.App.Controls;

/// <summary>The icon set: path data on a 24 × 24 grid. Tool icons carry the name of their tool kind.</summary>
public static class IconData
{
    public sealed record Definition(string Path, bool Filled = false, bool Dashed = false)
    {
        private Geometry? _geometry;

        public Geometry Geometry => _geometry ??= Geometry.Parse(Path);
    }

    private const string Circle = "M12,3 A9,9 0 1 1 11.99,3 Z";
    private const string Box = "M4,5 H20 V19 H4 Z";
    private const string Page = "M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19";

    private static readonly Dictionary<string, Definition> All = new()
    {
        // Image and illustration tools.
        ["Move"] = new("M12,3 V21 M3,12 H21 M9,6 L12,3 L15,6 M9,18 L12,21 L15,18 M6,9 L3,12 L6,15 M18,9 L21,12 L18,15"),
        ["RectangleSelect"] = new(Box, Dashed: true),
        ["EllipseSelect"] = new(Circle, Dashed: true),
        ["Lasso"] = new("M12,4 C17,4 21,6.5 21,9.5 C21,12.5 17,15 12,15 C7,15 3,12.5 3,9.5 C3,6.5 7,4 12,4 Z M7,14.5 C5,16 5,18 7,18 C9,18 9,16 7,16 M7,18 C7,20 6,21 4,21"),
        ["Subject"] = new("M12,5 A3.5,3.5 0 1 1 11.99,5 M5,20 C5,13.5 19,13.5 19,20 Z M2,2 H22 V22 H2 Z"),
        ["CutOut"] = new("M12,5 A3.5,3.5 0 1 1 11.99,5 M5,20 C5,13.5 19,13.5 19,20 M2,3 H4 M8,3 H10 M14,3 H16 M20,3 H22 M2,8 H4 M20,8 H22 M2,13 H3 M21,13 H22"),
        ["SelectReplace"] = new(Box, Dashed: true),
        ["SelectAdd"] = new("M3,3 H14 V8 M3,3 V14 H8 M16,10 V22 M10,16 H22"),
        ["SelectSubtract"] = new("M3,3 H14 V9 M3,3 V14 H8 M11,16 H22"),
        ["SelectIntersect"] = new("M3,3 H15 V15 H3 Z M9,9 H21 V21 H9 Z"),
        ["Brush"] = new("M20,4 L11,13 M9,13 C6,13 6,16 5,18 C4.5,19 3.5,19.5 3,20 C7,21 12,20 11.5,16 C11.3,14.3 10.5,13 9,13 Z"),
        ["Eraser"] = new("M4,15 L13,6 L20,13 L13,20 H9 Z M8.5,10.5 L15.5,17.5 M13,20 H21"),
        ["Spot"] = new("M8.5,3.5 L20.5,15.5 A3.5,3.5 0 0 1 15.5,20.5 L3.5,8.5 A3.5,3.5 0 0 1 8.5,3.5 Z M12,10.5 V10.6 M10.5,12 V12.1 M13.5,12 V12.1 M12,13.5 V13.6"),
        ["Clone"] = new("M9,10 A3.5,3.5 0 1 1 15,10 L14,14 H20 V18 H4 V14 H10 Z M5,21 H19"),
        ["Hide"] = new("M12,3 A9,9 0 0 0 12,21 M12,3 V21 M12,8 H7 M12,12 H4 M12,16 H7 M16,4 A9,9 0 0 1 18.5,5.8 M20.3,8.5 A9,9 0 0 1 21,12 M20.3,15.5 A9,9 0 0 1 18.5,18.2 M16,20 A9,9 0 0 1 15.5,20.3"),
        ["Straighten"] = new("M3,19 H21 M4,16 L19,6 M19,6 V11 M19,6 H14 M4,16 L6.5,19"),
        ["Effects"] = new("M3,3 H15 V15 H3 Z M18,8 H21 V21 H8 V18 M18,11.5 V18 H11.5"),
        ["Improve"] = new("M4,20 L14,10 M12,8 L16,12 M17,2 V6 M15,4 H19 M20,9 V12 M18.5,10.5 H21.5 M8,3 V6 M6.5,4.5 H9.5"),
        ["Before"] = new("M12,3 V21 M10,5 H3 V19 H10 M14,5 H21 V19 H14 M3,16 L7,11 L10,14"),
        ["ChevronUp"] = new("M5,15 L12,8 L19,15"),
        ["Fill"] = new("M5,11 L12,4 L19,11 L12,18 Z M5,11 H19 M12,4 L9,2 M21,15 C21,15 23,18 21,19 C19,18 21,15 21,15 Z"),
        ["Eyedropper"] = new("M4,20 L5,16 L14,7 L17,10 L8,19 Z M13,6 L18,11 M15,6 L17.5,3.5 C19,2.5 21.5,5 20.5,6.5 L18,9"),
        ["Text"] = new("M5,7 V5 H19 V7 M12,5 V19 M9,19 H15"),
        ["Crop"] = new("M7,2 V17 H22 M2,7 H17 V22"),
        ["Shape"] = new("M3,9 H14 V20 H3 Z M15,4 A5.5,5.5 0 1 1 14.99,4 Z"),
        ["Select"] = new("M6,3 L19,13 L12.5,14 L16,20.5 L13,22 L9.5,15.5 L6,19 Z"),
        ["DirectSelect"] = new("M7,4 L18,12.5 L12.5,13.5 L10,18.5 Z M16,16 H21 V21 H16 Z"),
        ["Pen"] = new("M12,3 L18,12 L15,18 H9 L6,12 Z M12,3 V11 M12,11 A1.8,1.8 0 1 1 11.99,11 M9,21 H15"),
        ["Pencil"] = new("M4,20 L5,15 L16,4 L20,8 L9,19 Z M14,6 L18,10"),
        ["Rectangle"] = new(Box),
        ["Ellipse"] = new(Circle),
        ["Line"] = new("M5,19 L19,5"),
        ["Polygon"] = new("M12,3 L14.6,8.9 L21,9.5 L16.2,13.8 L17.6,20.1 L12,16.8 L6.4,20.1 L7.8,13.8 L3,9.5 L9.4,8.9 Z"),

        // Lists and layers.
        ["Add"] = new("M12,5 V19 M5,12 H19"),
        ["Duplicate"] = new("M9,9 H20 V20 H9 Z M15,9 V4 H4 V15 H9"),
        ["Undo"] = new("M8,4 L3,9 L8,14 M3,9 H14 C22,9 22,20 14,20 H9"),
        ["Redo"] = new("M16,4 L21,9 L16,14 M21,9 H10 C2,9 2,20 10,20 H15"),
        ["Cut"] = new("M7,16 A2.8,2.8 0 1 1 6.99,16 M17,16 A2.8,2.8 0 1 1 16.99,16 M8.3,16.3 L17,3 M15.7,16.3 L7,3"),
        ["Copy"] = new("M8,3 H16 L20,7 V17 H8 Z M4,7 V21 H16"),
        ["Paste"] = new("M9,5 H5 V21 H19 V5 H15 M9,3 H15 V7 H9 Z M9,12 H15 M9,16 H13"),
        ["Resize"] = new("M4,4 H20 V20 H4 Z M8,16 L16,8 M11,8 H16 V13 M8,11 V16 H13"),
        ["RotateLeft"] = new("M4,4 V10 H10 M4.5,10 A8,8 0 1 1 4,14"),
        ["RotateRight"] = new("M20,4 V10 H14 M19.5,10 A8,8 0 1 0 20,14"),
        ["Adjust"] = new("M12,8 A4,4 0 1 1 11.99,8 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M19,5 L17.5,6.5 M6.5,17.5 L5,19"),
        ["Up"] = new("M12,20 V5 M6,11 L12,5 L18,11"),
        ["Down"] = new("M12,4 V19 M6,13 L12,19 L18,13"),
        ["MergeDown"] = new("M12,3 V13 M8,9 L12,13 L16,9 M4,17 H20 M4,21 H20"),
        ["Flatten"] = new("M12,3 L21,8 L12,13 L3,8 Z M3,16 H21 M3,20 H21"),
        ["Trash"] = new("M4,6 H20 M9,6 V3 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17"),
        ["Eye"] = new("M2,12 C5,7 8,5.5 12,5.5 C16,5.5 19,7 22,12 C19,17 16,18.5 12,18.5 C8,18.5 5,17 2,12 Z M12,9 A3,3 0 1 1 11.99,9 Z"),
        ["EyeOff"] = new("M2,12 C5,7 8,5.5 12,5.5 C16,5.5 19,7 22,12 C19,17 16,18.5 12,18.5 C8,18.5 5,17 2,12 Z M4,20 L20,4"),
        ["Lock"] = new("M5,11 H19 V21 H5 Z M8,11 V8 C8,2.5 16,2.5 16,8 V11"),
        ["Unlock"] = new("M5,11 H19 V21 H5 Z M8,11 V8 C8,3 14,2 15.5,6"),
        ["Swap"] = new("M7,4 V18 M3,14 L7,18 L11,14 M17,20 V6 M13,10 L17,6 L21,10"),
        ["Close"] = new("M7,7 L17,17 M17,7 L7,17"),
        ["Record"] = new("M12,6 A6,6 0 1 1 11.99,6 Z", Filled: true),
        ["Stop"] = new("M7,7 H17 V17 H7 Z", Filled: true),
        ["ChevronRight"] = new("M9,5 L16,12 L9,19"),
        ["ChevronDown"] = new("M5,9 L12,16 L19,9"),
        ["NewFolder"] = new("M3,6 H9 L11,8 H21 V19 H3 Z M12,10.5 V16.5 M9,13.5 H15"),
        ["Layer"] = new("M12,3 L21,8 L12,13 L3,8 Z M3,14 L12,19 L21,14"),

        // Arranging objects.
        ["Group"] = new("M3,3 H8 M3,3 V8 M16,3 H21 V8 M3,16 V21 H8 M16,21 H21 V16 M8,8 H14 V14 H8 Z M11,14 V16 H16 V11 H14"),
        ["Ungroup"] = new("M3,3 H12 V12 H3 Z M12,12 H21 V21 H12 Z"),
        ["BringToFront"] = new("M4,3 H20 M12,21 V7 M7,12 L12,7 L17,12"),
        ["BringForward"] = new("M12,19 V6 M7,11 L12,6 L17,11"),
        ["SendBackward"] = new("M12,5 V18 M7,13 L12,18 L17,13"),
        ["SendToBack"] = new("M4,21 H20 M12,3 V17 M7,12 L12,17 L17,12"),
        ["AlignLeft"] = new("M3,3 V21 M6,6 H18 V10 H6 Z M6,14 H13 V18 H6 Z"),
        ["AlignCenterHorizontal"] = new("M12,3 V6 M12,10 V14 M12,18 V21 M5,6 H19 V10 H5 Z M8,14 H16 V18 H8 Z"),
        ["AlignRight"] = new("M21,3 V21 M6,6 H18 V10 H6 Z M11,14 H18 V18 H11 Z"),
        ["AlignTop"] = new("M3,3 H21 M6,6 H10 V18 H6 Z M14,6 H18 V13 H14 Z"),
        ["AlignCenterVertical"] = new("M3,12 H6 M10,12 H14 M18,12 H21 M6,5 H10 V19 H6 Z M14,8 H18 V16 H14 Z"),
        ["AlignBottom"] = new("M3,21 H21 M6,6 H10 V18 H6 Z M14,11 H18 V18 H14 Z"),
        ["DistributeHorizontal"] = new("M4,3 V21 M20,3 V21 M10,7 H14 V17 H10 Z"),
        ["DistributeVertical"] = new("M3,4 H21 M3,20 H21 M7,10 H17 V14 H7 Z"),
        ["SnapObjects"] = new("M5,4 H10 V13 C10,16 14,16 14,13 V4 H19 V13 C19,23 5,23 5,13 Z M5,8 H10 M14,8 H19"),
        ["SnapGrid"] = new("M4,4 H20 V20 H4 Z M12,4 V20 M4,12 H20 M12,12 A2,2 0 1 1 11.99,12 Z"),
        ["Grid"] = new("M4,4 H20 V20 H4 Z M9.3,4 V20 M14.6,4 V20 M4,9.3 H20 M4,14.6 H20"),

        // Video.
        ["SkipStart"] = new("M6,5 V19 M19,5 L9,12 L19,19 Z"),
        ["StepBack"] = new("M15,6 L7,12 L15,18 Z M18,6 V18"),
        ["Play"] = new("M7,4 L20,12 L7,20 Z", Filled: true),
        ["Pause"] = new("M7,5 H10 V19 H7 Z M14,5 H17 V19 H14 Z", Filled: true),
        ["StepForward"] = new("M9,6 L17,12 L9,18 Z M6,6 V18"),
        ["SkipEnd"] = new("M18,5 V19 M5,5 L15,12 L5,19 Z"),
        ["Split"] = new("M6,4 A2.5,2.5 0 1 1 5.99,4 M6,15 A2.5,2.5 0 1 1 5.99,15 M8,8 L20,18 M8,16 L20,6"),
        ["RippleDelete"] = new("M3,5 V19 M21,5 V19 M6,12 H10 M8,9 L11,12 L8,15 M18,12 H14 M16,9 L13,12 L16,15"),
        ["Dissolve"] = new("M3,6 H15 V18 H3 Z M9,6 H21 V18 H9 Z"),
        ["FadeBlack"] = new("M3,19 L21,5 V19 Z", Filled: true),
        ["FadeWhite"] = new("M3,19 L21,5 V19 Z M3,5 V19"),
        ["Settings"] = new("M4,7 H20 M4,12 H20 M4,17 H20 M9,5 V9 M15,10 V14 M8,15 V19"),
        ["More"] = new("M5,12 H6 M11.5,12 H12.5 M18,12 H19"),
        ["Silence"] = new("M3,12 H5 M7,8 V16 M10,10 V14 M17,7 V17 M20,10 V14 M12,9 L15,15 M15,9 L12,15"),
        ["Summary"] = new("M5,6 H19 M5,11 H15 M5,16 H11 M15,15 L18,18 L22,12"),
        ["Duck"] = new("M9,17 V5 L19,3 V14 M9,17 A2.5,2.5 0 1 1 8.99,17 M19,14 A2.5,2.5 0 1 1 18.99,14 M2,9 L5,12 L8,9"),
        ["Marker"] = new("M6,21 V4 H18 L14,8.5 L18,13 H6"),
        ["Freeze"] = new("M12,3 V21 M4,7.5 L20,16.5 M20,7.5 L4,16.5 M9,4 L12,7 L15,4 M9,20 L12,17 L15,20"),
        ["Subtitles"] = new("M3,5 H21 V19 H3 Z M6,12 H11 M13,12 H18 M6,15.5 H15"),
        ["Wand"] = new("M4,20 L14,10 M14,4 V7 M14,13 V16 M8,10 H11 M17,10 H20 M10,6 L12,8 M18,6 L16,8 M18,14 L16,12"),
        ["DetachAudio"] = new("M4,4 H20 V10 H4 Z M5,18 V16 M8,20 V14 M11,19 V15 M14,21 V13 M17,19 V15 M20,18 V16"),
        ["ZoomIn"] = new("M10,3 A7,7 0 1 1 9.99,3 M15,15 L21,21 M7,10 H13 M10,7 V13"),
        ["ZoomOut"] = new("M10,3 A7,7 0 1 1 9.99,3 M15,15 L21,21 M7,10 H13"),
        ["Fit"] = new("M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16 M7,12 H17 M10,9 L7,12 L10,15 M14,9 L17,12 L14,15"),
        ["Import"] = new("M12,3 V15 M7,10 L12,15 L17,10 M4,17 V21 H20 V17"),
        ["Export"] = new("M12,15 V3 M7,8 L12,3 L17,8 M4,17 V21 H20 V17"),
        ["AddToTimeline"] = new("M3,15 H21 V20 H3 Z M12,3 V12 M8,8 L12,12 L16,8"),
        ["Title"] = new("M5,5 H19 V8 M12,5 V19 M9,19 H15"),

        // Kinds of file and document.
        ["Image"] = new("M3,5 H21 V19 H3 Z M8,8 A1.8,1.8 0 1 1 7.99,8 M3,17 L9,12 L13,15.5 L16,13 L21,17"),
        ["Illustration"] = new("M4,4 H9 V9 H4 Z M15,15 H20 V20 H15 Z M9,6.5 C15,6.5 17.5,9 17.5,15"),
        ["Info"] = new("M12,3 A9,9 0 1 1 11.99,3 Z M12,11 V17 M12,7.5 V8"),

        // Track switches.
        ["Speaker"] = new("M4,9 H8 L13,5 V19 L8,15 H4 Z M16,9 C17.5,10.5 17.5,13.5 16,15 M18.5,6.5 C21.5,9.5 21.5,14.5 18.5,17.5"),
        ["SpeakerMuted"] = new("M4,9 H8 L13,5 V19 L8,15 H4 Z M16,9 L22,15 M22,9 L16,15"),
        ["Headphones"] = new("M4,17 V12 C4,7.5 7.5,4 12,4 C16.5,4 20,7.5 20,12 V17 M4,14 H8 V20 H4 Z M16,14 H20 V20 H16 Z"),
        ["Microphone"] = new("M9,6 C9,2 15,2 15,6 V11 C15,15 9,15 9,11 Z M5,11 C5,20 19,20 19,11 M12,18 V21 M8,21 H16"),
        ["Video"] = new("M3,6 H15 V18 H3 Z M15,10 L21,7 V17 L15,14"),
        ["Audio"] = new("M9,18 V5 L20,3 V16 M6,15.5 A2.8,2.8 0 1 1 5.99,15.5 M17,13.5 A2.8,2.8 0 1 1 16.99,13.5"),
        ["Folder"] = new("M3,6 H10 L12,8 H21 V19 H3 Z"),
        ["File"] = new(Page),
    };

    public static Definition? Find(string name) => All.GetValueOrDefault(name);
}
