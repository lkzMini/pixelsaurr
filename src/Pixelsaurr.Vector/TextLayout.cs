using System.Collections.Concurrent;
using Pixelsaurr.Core.Vector;
using SkiaSharp;

namespace Pixelsaurr.Vector;

/// <summary>Lays out <see cref="TextGeometry"/>: one line per '\n', the first baseline at y = 0.</summary>
public static class TextLayout
{
    private static readonly ConcurrentDictionary<(string Family, bool Bold, bool Italic), SKTypeface> Typefaces = new();

    /// <summary>
    /// Matched once per family and style: a fontconfig match costs milliseconds, which on a scene with a hundred
    /// texts made every re-record take hundreds of milliseconds. Typefaces are shared and never disposed.
    /// </summary>
    public static SKTypeface Typeface(TextGeometry text) =>
        Typefaces.GetOrAdd((text.FontFamily, text.Bold, text.Italic), key => SKTypeface.FromFamilyName(
            key.Family,
            key.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
            SKFontStyleWidth.Normal,
            key.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright) ?? SKTypeface.Default);

    public static SKFont Font(TextGeometry text) => new(Typeface(text), (float)text.FontSize) { Subpixel = true };

    public static string[] Lines(TextGeometry text) => text.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    /// <summary>Each line with its baseline origin (x depends on the alignment, measured from x = 0).</summary>
    public static IReadOnlyList<(string Line, SKPoint Origin)> Layout(TextGeometry text, SKFont font)
    {
        var lines = Lines(text);
        var result = new List<(string, SKPoint)>(lines.Length);
        for (var i = 0; i < lines.Length; i++)
        {
            var width = font.MeasureText(lines[i]);
            var x = text.Alignment switch
            {
                TextAlignment.Center => -width / 2,
                TextAlignment.Right => -width,
                _ => 0,
            };
            result.Add((lines[i], new SKPoint(x, i * font.Spacing)));
        }

        return result;
    }

    public static void AddText(SKPath path, TextGeometry text)
    {
        using var font = Font(text);
        foreach (var (line, origin) in Layout(text, font))
        {
            using var glyphs = font.GetTextPath(line, origin);
            path.AddPath(glyphs);
        }
    }
}
