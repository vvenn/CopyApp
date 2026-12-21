using System.Xml.Linq;
using Xunit;

namespace CopyApp.Tests;

public sealed class LocalizationResourceTests
{
    private static string FindStringsRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "CopyApp", "Strings");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate src/CopyApp/Strings directory.");
    }

    private static Dictionary<string, string> ReadResw(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Descendants("data")
            .ToDictionary(
                d => d.Attribute("name")!.Value,
                d => d.Element("value")!.Value,
                StringComparer.Ordinal);
    }

    [Fact]
    public void AllThreeLanguages_HaveIdenticalKeysAndNonEmptyValues()
    {
        var root = FindStringsRoot();
        var en = ReadResw(Path.Combine(root, "en-US", "Resources.resw"));
        var de = ReadResw(Path.Combine(root, "de-DE", "Resources.resw"));
        var ru = ReadResw(Path.Combine(root, "ru-RU", "Resources.resw"));

        Assert.NotEmpty(en);
        Assert.Equal(en.Keys.OrderBy(k => k), de.Keys.OrderBy(k => k));
        Assert.Equal(en.Keys.OrderBy(k => k), ru.Keys.OrderBy(k => k));

        Assert.All(en, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"Empty en-US value for {kv.Key}"));
        Assert.All(de, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"Empty de-DE value for {kv.Key}"));
        Assert.All(ru, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"Empty ru-RU value for {kv.Key}"));
    }
}
