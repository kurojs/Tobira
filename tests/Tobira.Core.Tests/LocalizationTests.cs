using System.Text.RegularExpressions;
using System.Xml.Linq;
using Tobira.Core.Catalog;

namespace Tobira.Core.Tests;

public partial class LocalizationTests
{
    private static readonly string AppDirectory = Path.Combine(FindRoot(), "src", "Tobira.App");

    [Fact]
    public void Every_language_has_the_same_keys_and_placeholders()
    {
        var english = Load("en-US");
        foreach (var language in new[] { "ja-JP", "es-ES" })
        {
            var other = Load(language);
            Assert.Equal(english.Keys.Order(), other.Keys.Order());
            foreach (var key in english.Keys)
            {
                Assert.Equal(Placeholders(english[key]), Placeholders(other[key]));
                Assert.NotEmpty(other[key]);
            }
        }
    }

    [Fact]
    public void Every_key_used_by_the_app_exists()
    {
        var keys = Load("en-US").Keys.ToHashSet();
        var used = Sources().SelectMany(path => KeyUse().Matches(File.ReadAllText(path)))
            .Select(match => match.Groups[1].Value)
            .Concat(RegionSettings.Codes.Select(code => "Region_" + (code.Length == 0 ? "global" : code)));

        Assert.Empty(used.Where(key => !keys.Contains(key)).Distinct());
    }

    private static string[] Placeholders(string value) =>
        Placeholder().Matches(value).Select(match => match.Value).Order().ToArray();

    private static Dictionary<string, string> Load(string language) =>
        XDocument.Load(Path.Combine(AppDirectory, "Strings", language, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string)data.Element("value")!);

    private static IEnumerable<string> Sources() =>
        Directory.EnumerateFiles(AppDirectory, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs") || path.EndsWith(".xaml"))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Tobira.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Tobira.slnx not found.");
    }

    [GeneratedRegex("""(?:L\.[TF]\("|Loc Key=)([A-Za-z0-9]+)(?=["}])""")]
    private static partial Regex KeyUse();

    [GeneratedRegex(@"\{\d[^}]*\}")]
    private static partial Regex Placeholder();
}
