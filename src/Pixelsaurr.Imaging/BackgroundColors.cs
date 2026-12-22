using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Imaging;

/// <summary>
/// The colours that fill the top and the sides of a picture. The bottom edge does not say which they are, because that is
/// where people and things stand.
/// </summary>
internal static class BackgroundColors
{
    private const int Most = 6;
    private const double LeastShare = 0.06;

    /// <summary>How much the colour of one thing (a wall, a table) changes along the edge.</summary>
    private const int Spread = 24;

    /// <summary>None when the edges have no colour in common.</summary>
    public static uint[] Of(PixelBuffer pixels)
    {
        var (width, height) = (pixels.Width, pixels.Height);
        var edge = Enumerable.Range(0, width)
            .Concat(Enumerable.Range(0, height * 2 / 3).SelectMany(y => (IEnumerable<int>)[y * width, (y * width) + width - 1]))
            .Select(i => BitConverter.ToUInt32(pixels.Pixels, i * 4)).ToList();
        var least = edge.Count * LeastShare;
        var main = new List<uint>();
        var rest = edge;
        while (main.Count < Most && rest.Count > 0)
        {
            var color = Average(rest.GroupBy(c => c & 0xF0F0F0F0).MaxBy(g => g.Count())!);
            var left = rest.Where(c => !IsNear(c, color, Spread)).ToList();
            if (rest.Count - left.Count < least)
            {
                break;
            }

            main.Add(color);
            rest = left;
        }

        AddShades(main, rest);

        // With each shade in the list, a low tolerance is enough for all of the background.
        const int MostShades = 32;
        const double LeastShadeShare = 0.002;
        return [.. edge.Where(c => main.Exists(m => IsNear(c, m, Spread))).GroupBy(c => c & 0xF0F0F0F0)
            .Where(g => g.Count() >= edge.Count * LeastShadeShare).OrderByDescending(g => g.Count()).Take(MostShades).Select(Average)];
    }

    /// <summary>A sky or a wall changes little by little: takes the colours that are left between or next to those found.</summary>
    private static void AddShades(List<uint> colors, List<uint> rest)
    {
        const int MostShades = 8;
        for (var i = 0; i < MostShades && rest.Count > 0; i++)
        {
            var next = rest.Where(c => colors.Exists(m => IsNear(c, m, Spread * 3 / 2))).GroupBy(c => c & 0xF8F8F8F8).MaxBy(g => g.Count());
            if (next is null)
            {
                return;
            }

            var color = Average(next);
            colors.Add(color);
            rest = [.. rest.Where(c => !IsNear(c, color, Spread))];
        }
    }

    private static bool IsNear(uint a, uint b, int tolerance)
    {
        for (var shift = 0; shift < 32; shift += 8)
        {
            if (Math.Abs((int)((a >> shift) & 0xFF) - (int)((b >> shift) & 0xFF)) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static uint Average(IEnumerable<uint> colors)
    {
        long b = 0, g = 0, r = 0, a = 0, count = 0;
        foreach (var c in colors)
        {
            (b, g, r, a, count) = (b + (c & 0xFF), g + ((c >> 8) & 0xFF), r + ((c >> 16) & 0xFF), a + (c >> 24), count + 1);
        }

        return (uint)(b / count) | ((uint)(g / count) << 8) | ((uint)(r / count) << 16) | ((uint)(a / count) << 24);
    }
}
