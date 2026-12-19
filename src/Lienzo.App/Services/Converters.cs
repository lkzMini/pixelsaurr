using System.Globalization;
using Avalonia.Data.Converters;

namespace Lienzo.App.Services;

public static class Converters
{
    /// <summary>True when the bound value, as text, equals the converter parameter.</summary>
    public static readonly IValueConverter EqualsParameter = new FuncValueConverter<object?, object?, bool>(
        (value, parameter) => string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), Convert.ToString(parameter, CultureInfo.InvariantCulture), StringComparison.Ordinal));

    /// <summary>0–1 opacity as a whole percentage.</summary>
    public static readonly IValueConverter Percent = new FuncValueConverter<double, string>(v => $"{v * 100:0} %");
}
