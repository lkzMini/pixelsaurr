using Lienzo.App.Controls;
using Lienzo.App.ViewModels;

namespace Lienzo.App.Tests;

public sealed class IconTests
{
    [Fact]
    public void Every_tool_has_an_icon() =>
        Assert.All(
            Enum.GetNames<RasterToolKind>().Concat(Enum.GetNames<VectorToolKind>()),
            name => Assert.NotNull(IconData.Find(name)));

    [Fact]
    public void Every_icon_named_in_a_view_exists()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "Lienzo.sln")))
        {
            root = root.Parent!;
        }

        var names = Directory.EnumerateFiles(Path.Combine(root.FullName, "src", "Lienzo.App", "Views"), "*.axaml")
            .SelectMany(file => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "Icon Kind=\"([A-Za-z]+)\""))
            .Select(match => match.Groups[1].Value)
            .Distinct();

        Assert.All(names, name => Assert.True(IconData.Find(name) is not null, name));
    }
}
