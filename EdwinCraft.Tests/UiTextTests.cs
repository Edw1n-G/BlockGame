using System.Text.RegularExpressions;
using EdwinCraft.Core.Content;
using EdwinCraft.Input;

namespace EdwinCraft.Tests;

public class UiTextTests
{
    [Fact]
    public void EveryTextKeyUsedInTheCodeExistsInTheDefaultLanguage()
    {
        UiText.Load(UiText.DefaultLanguage);
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "EdwinCraft"), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
                                 !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(file), @"\bT\(""([a-z0-9_.]+)""")) used.Add(match.Groups[1].Value);
        }
        foreach (var info in ActionCatalog.All)
        {
            used.Add(info.Label);
            if (info.Hint != null) used.Add(info.Hint);
            if (info.Name != null) used.Add(info.Name);
        }

        Assert.True(used.Count > 50, $"only {used.Count} text keys found in the code");
        var missing = used.Where(key => !UiText.All.ContainsKey(key)).ToList();
        Assert.True(missing.Count == 0, "Missing in de.json: " + string.Join(", ", missing));
    }

    [Fact]
    public void ALanguageFallsBackToTheDefaultAndAModReplacesSingleTexts()
    {
        string root = Path.Combine(Path.GetTempPath(), "text-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "core", "Text"));
            Directory.CreateDirectory(Path.Combine(root, "mymod", "Text"));
            File.WriteAllText(Path.Combine(root, "core", "Text", "de.json"), """{ "a": "Weiter", "b": "Los", "n": "{0} weitere" }""");
            File.WriteAllText(Path.Combine(root, "core", "Text", "en.json"), """{ "a": "Resume" }""");
            File.WriteAllText(Path.Combine(root, "mymod", "Text", "de.json"), """{ "b": "Ab geht's" }""");

            var german = UiText.ReadTable("de", root);
            Assert.Equal("Weiter", german["a"]);
            Assert.Equal("Ab geht's", german["b"]);

            var english = UiText.ReadTable("en", root);
            Assert.Equal("Resume", english["a"]);
            Assert.Equal("Ab geht's", english["b"]);
            Assert.Equal("{0} weitere", english["n"]);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AMissingKeyShowsTheKeyAndArgumentsAreFilledIn()
    {
        Assert.Equal("no.such.key", UiText.T("no.such.key"));
        Assert.Equal("Gewählt: Seed 7", UiText.T("menu.worlds.chosen", 7));
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "EdwinCraft.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("EdwinCraft.sln not found above " + AppContext.BaseDirectory);
    }
}
