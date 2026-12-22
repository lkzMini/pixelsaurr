using System.Xml.Linq;
using Pixelsaurr.App.Services;
using Pixelsaurr.Core.Settings;

namespace Pixelsaurr.App.Tests;

public class LocalizationTests
{
    private static readonly string ResourceFolder = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Pixelsaurr.App", "Resources"));

    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(Path.Combine(ResourceFolder, file)).Root!.Elements("data")
            .ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")!.Value);

    [Fact]
    public void Spanish_and_english_have_the_same_keys()
    {
        var english = Read("Strings.resx");
        var spanish = Read("Strings.es.resx");

        Assert.Empty(spanish.Keys.Except(english.Keys));
        Assert.Empty(english.Keys.Except(spanish.Keys));
    }

    [Fact]
    public void Format_placeholders_match_between_languages()
    {
        var english = Read("Strings.resx");
        var spanish = Read("Strings.es.resx");
        static string Placeholders(string text) =>
            string.Join(",", System.Text.RegularExpressions.Regex.Matches(text, @"\{\d+\}").Select(m => m.Value).Order());

        foreach (var (key, value) in spanish)
        {
            Assert.True(Placeholders(value) == Placeholders(english[key]), $"Placeholder mismatch in {key}");
        }
    }

    [Fact]
    public void Every_key_used_in_code_exists()
    {
        var keys = Read("Strings.resx").Keys.ToHashSet();
        var source = Path.GetFullPath(Path.Combine(ResourceFolder, ".."));
        var used = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".axaml", StringComparison.Ordinal))
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f),
                @"(?:Tr |Loc\[""|Loc\.Format\(""|Instance\[""|Instance\.Format\(""|loc\[""|loc\.Format\("")([A-Z][A-Za-z0-9]+_[A-Za-z0-9_]+)")
                .Select(m => m.Groups[1].Value))
            .ToHashSet();

        Assert.NotEmpty(used);
        Assert.Empty(used.Except(keys));
    }

    [Fact]
    public void English_is_the_default_and_spanish_resolves()
    {
        Assert.Equal("en", new AppSettings().Language);
        try
        {
            Localizer.Instance.SetLanguage("en");
            Assert.Equal("Open…", Localizer.Instance["Cmd_Open"]);
            Localizer.Instance.SetLanguage("es");
            Assert.Equal("Abrir…", Localizer.Instance["Cmd_Open"]);
        }
        finally
        {
            Localizer.Instance.SetLanguage("en");
        }
    }
}
