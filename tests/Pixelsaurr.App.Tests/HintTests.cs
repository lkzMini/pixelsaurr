using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Pixelsaurr.App.Tests;

/// <summary>Every control of the views explains itself (docs/DESIGN.md). Checked on the XAML, without a UI.</summary>
public class HintTests
{
    private static readonly HashSet<string> Controls =
        ["Button", "ToggleButton", "ComboBox", "CheckBox", "Slider", "ValueSlider", "ValueText", "NumericUpDown", "TextBox", "ColorPicker", "MenuItem", "GridSplitter"];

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

    /// <summary>Every slider holds on to its normal value, says which one it is and lets it be typed (docs/DECISIONS.md D-048).</summary>
    [Fact]
    public void Every_slider_is_of_the_same_kind_and_its_number_can_be_typed()
    {
        var wrong = new List<string>();
        foreach (var file in Directory.EnumerateFiles(ViewsFolder(), "*.axaml"))
        {
            var elements = XDocument.Load(file).Descendants().ToList();
            wrong.AddRange(elements.Where(e => e.Name.LocalName == "Slider").Select(e => $"{Path.GetFileName(file)}: plain Slider"));
            foreach (var slider in elements.Where(e => e.Name.LocalName == "ValueSlider"))
            {
                var value = slider.Attribute("Value")!.Value;
                var name = slider.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name")?.Value;
                var isTyped = elements.Any(e => (e.Name.LocalName == "NumericUpDown" && e.Attribute("Value")?.Value == value)
                    || (e.Name.LocalName == "ValueText" && name is not null && e.Attribute("Slider")?.Value == $"{{Binding #{name}}}"));
                if (slider.Attribute("Normal") is null || !isTyped)
                {
                    wrong.Add($"{Path.GetFileName(file)}: {value}");
                }
            }
        }

        Assert.Empty(wrong);
    }

    private static string ViewsFolder([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "Pixelsaurr.App", "Views"));
}
