using System.Text.RegularExpressions;
using EdwinCraft.Core.Content;
using EdwinCraft.Input;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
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

    /// <summary>For every language there is, so a new one is checked without a new test.</summary>
    [Fact]
    public void EveryLanguageFitsTheTextsOfTheDefaultOne()
    {
        static IEnumerable<string> Places(string text) => Regex.Matches(text, @"\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order();
        var all = UiText.ReadTable(UiText.DefaultLanguage);
        foreach (var (language, _) in UiText.Languages())
        {
            var missing = UiText.Missing(language);
            // Unknown keys are fine: they do nothing, and a mod can bring its own.
            var texts = UiText.ReadTable(language).Where(t => !missing.ContainsKey(t.Key) && all.ContainsKey(t.Key));
            var wrong = texts.Where(t => !Places(t.Value).SequenceEqual(Places(all[t.Key]))).Select(t => t.Key).ToList();
            Assert.True(wrong.Count == 0, $"{language} has other placeholders in: {string.Join(", ", wrong)}");
        }
    }

    [Fact]
    public void TheCommonLanguageIsNearlyComplete()
    {
        // The block files have the English names. A few new texts may still wait for their translation.
        int missing = UiText.Missing(UiText.CommonLanguage).Keys.Count(key => !key.StartsWith("block."));
        Assert.InRange(missing, 0, UiText.ReadTable(UiText.DefaultLanguage).Count / 10);
    }

    [Fact]
    public void ANewLanguageNeedsOnlyFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), "text-" + Guid.NewGuid().ToString("N"));
        string core = Path.Combine(root, "core", "Text"), mod = Path.Combine(root, "slavic", "Text");
        try
        {
            Directory.CreateDirectory(core);
            Directory.CreateDirectory(Path.Combine(mod, "ru"));
            void Write(string folder, string file, string json) => File.WriteAllText(Path.Combine(folder, file), json);
            Write(core, "de.json", """{ "language.name": "Deutsch", "a": "A", "b": "B", "c": "C", "n": "{0} {0:plural:Ziel|Ziele}, {1:N1}" }""");
            Write(core, "en.json", """{ "language.name": "English", "a": "a", "b": "b" }""");
            Write(mod, "ru.json", """
                { "language.name": "Русский", "language.plural": "n%10==1 && n%100!=11 ? 0 : n%10>=2 && n%10<=4 && (n%100<10 || n%100>=20) ? 1 : 2",
                  "a": "а", "n": "{0} {0:plural:цель|цели|целей}, {1:N1}" }
                """);
            Write(mod, "ru-XX.json", """{ "language.name": "Р2" }""");
            Write(mod, "be.json", """{ "language.name": "Беларуская", "language.fallback": "ru" }""");
            Write(mod, "broken.json", "{ nope");
            File.WriteAllBytes(Path.Combine(mod, "ru", "letters.ttf"), []);

            Assert.Equal(["Deutsch", "English", "Беларуская", "Р2", "Русский"], UiText.Languages(root).Select(l => l.Name));
            Assert.Equal("letters.ttf", Path.GetFileName(Assert.Single(UiText.Fonts("ru", root))));
            Assert.Empty(UiText.Fonts("de", root));

            // Its own text, then English, then the default language.
            UiText.Load("ru", root);
            Assert.Equal(("а", "b", "C"), (UiText.T("a"), UiText.T("b"), UiText.T("c")));
            Assert.Equal(["1 цель", "3 цели", "5 целей", "11 целей", "21 цель"],
                new[] { 1, 3, 5, 11, 21 }.Select(n => UiText.T("n", n, 0.5f).Split(',')[0]));
            Assert.Equal(["b", "c"], UiText.Missing("ru", root).Keys);

            // A region and a language that names a fallback use the other one's texts and plural forms.
            foreach (string relative in new[] { "ru-XX", "be" })
            {
                UiText.Load(relative, root);
                Assert.Equal("а", UiText.Own("a"));
                Assert.StartsWith("5 целей", UiText.T("n", 5, 0.5f));
            }
        }
        finally
        {
            UiText.Load(UiText.DefaultLanguage);
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void TheSystemsLanguageIsTheFirstChoice()
    {
        static string For(string culture) => UiText.ForSystem(System.Globalization.CultureInfo.GetCultureInfo(culture));
        Assert.Equal("de", For("de-AT"));
        Assert.Equal("en", For("en-US"));
        Assert.Equal("en", For("is-IS"));
        Assert.Equal(UiText.DefaultLanguage, For(""));
    }

    [Theory]
    [InlineData("n != 1", "1011")]
    [InlineData("n > 1", "0011")]
    [InlineData("0", "0000")]
    [InlineData("(n==1) ? 0 : (n>=2 && n<=4) ? 1 : 2", "2011")]
    public void PluralFormulasGiveTheForm(string formula, string formsFor0To3)
    {
        var rule = PluralRule.Parse(formula);
        Assert.Equal(formsFor0To3, string.Concat(Enumerable.Range(0, 4).Select(n => rule.Form(n))));
        Assert.Equal("a", rule.Choose(7, ["a"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("n ? 1")]
    [InlineData("(n")]
    [InlineData("n $ 1")]
    [InlineData("n 1")]
    public void AWrongPluralFormulaIsRefused(string formula) => Assert.Throws<FormatException>(() => PluralRule.Parse(formula));

    [Fact]
    public void BlocksHaveNamesInTheChosenLanguage()
    {
        using var session = new EdwinCraft.Core.Engine.EngineSession(new EdwinCraft.Core.Settings.GameSettings());
        var registry = session.BlockRegistry;
        ushort planks = registry.GetBlockId("core:wood_planks");
        Assert.Contains(("en", "English"), UiText.Languages());
        Assert.Contains(("de", "Deutsch"), UiText.Languages());
        try
        {
            Assert.Equal("Bretter", registry.GetDisplayName(planks));
            // English takes the names from the block files instead of the German ones.
            UiText.Load("en");
            Assert.Equal("Wood Planks", registry.GetDisplayName(planks));
            Assert.Equal("Inventory", UiText.T("inventory.title"));
        }
        finally
        {
            UiText.Load(UiText.DefaultLanguage);
        }
    }

    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "EdwinCraft.sln"))) return dir.FullName;
        throw new DirectoryNotFoundException("EdwinCraft.sln not found above " + AppContext.BaseDirectory);
    }
}
