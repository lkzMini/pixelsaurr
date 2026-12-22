namespace Pixelsaurr.Imaging;

/// <summary>Conversions between straight and premultiplied BGRA.</summary>
public static class PixelMath
{
    public static void Premultiply(Span<byte> bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var a = bgra[i + 3];
            if (a == 255)
            {
                continue;
            }

            bgra[i] = Mul(bgra[i], a);
            bgra[i + 1] = Mul(bgra[i + 1], a);
            bgra[i + 2] = Mul(bgra[i + 2], a);
        }
    }

    public static void Unpremultiply(Span<byte> bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var a = bgra[i + 3];
            if (a is 255 or 0)
            {
                continue;
            }

            bgra[i] = Div(bgra[i], a);
            bgra[i + 1] = Div(bgra[i + 1], a);
            bgra[i + 2] = Div(bgra[i + 2], a);
        }
    }

    /// <summary>Rounded c × a / 255.</summary>
    public static byte Mul(int c, int a)
    {
        var t = (c * a) + 128;
        return (byte)((t + (t >> 8)) >> 8);
    }

    /// <summary><paramref name="a"/> turning into <paramref name="b"/> as <paramref name="amount"/> goes from 0 to 255.</summary>
    public static byte Mix(byte a, byte b, int amount) => (byte)(((a * (255 - amount)) + (b * amount) + 127) / 255);

    private static byte Div(int c, int a) => (byte)Math.Min(255, ((c * 255) + (a / 2)) / a);
}
