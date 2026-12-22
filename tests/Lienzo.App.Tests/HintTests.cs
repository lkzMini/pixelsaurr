using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Lienzo.App.Tests;

/// <summary>Every control of the views explains itself (docs/DESIGN.md). Checked on the XAML, without a UI.</summary>
public class HintTests
{
    private static readonly HashSet<string> Controls =
        ["Button", "ToggleButton", "ComboBox", "CheckBox", "Slider", "NumericUpDown", "TextBox", "ColorPicker", "MenuItem", "GridSplitter"];

    [Fact]
    public void Every_control_of_the_views_has_a_tooltip()
    {
        var missing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ViewsFolder(), "*.axaml"))
        {
            foreach (var element in XDocument.Load(file).Descendants())
            {
                // The entries of the menu bar only open their menu.
                var opensMenuBarMenu = element.Name.LocalName == "MenuItem" && element.Parent?.Name.LocalName == "Menu";
                if (Controls.Contains(element.Name.LocalName) && !opensMenuBarMenu
                    && !element.Attributes().Any(a => a.Name.LocalName == "Hint.Tip"))
                {
                    missing.Add($"{Path.GetFileName(file)}: {element.Name.LocalName} {string.Join(' ', element.Attributes().Take(2))}");
                }
            }
        }

        Assert.Empty(missing);
    }

    private static string ViewsFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Lienzo.App", "Views"));
}
