using System.Globalization;
using Avalonia.Data.Converters;

namespace Pixelsaurr.App.Services;

public static class Converters
{
    /// <summary>True when the bound value, as text, equals the converter parameter.</summary>
    public static readonly IValueConverter EqualsParameter = new FuncValueConverter<object?, object?, bool>(
        (value, parameter) => string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), Convert.ToString(parameter, CultureInfo.InvariantCulture), StringComparison.Ordinal));

    private static readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap> Bitmaps = [];

    /// <summary>Loads a thumbnail file (cached on disk, small) as a bitmap; null if the path is empty or unreadable.</summary>
    public static readonly IValueConverter PathToBitmap = new FuncValueConverter<string?, Avalonia.Media.Imaging.Bitmap?>(path =>
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        if (!Bitmaps.TryGetValue(path, out var bitmap))
        {
            try
            {
                bitmap = new Avalonia.Media.Imaging.Bitmap(path);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException)
            {
                return null;
            }

            Bitmaps[path] = bitmap;
        }

        return bitmap;
    });

    /// <summary>0–1 opacity as a whole percentage.</summary>
    public static readonly IValueConverter Percent = new FuncValueConverter<double, string>(v => $"{v * 100:0} %");
}
