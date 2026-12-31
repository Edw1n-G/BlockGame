using System.Text.Json.Nodes;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Caverns;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Terrain.Structures;
using EdwinCraft.Networking;

namespace EdwinCraft.Tests;

public sealed class ModTests : IDisposable
{
    private readonly string _mods = Directory.CreateTempSubdirectory("mods-").FullName;
    public void Dispose() => Directory.Delete(_mods, recursive: true);

    private void Write(string path, string text)
    {
        path = Path.Combine(_mods, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Mod(string id, string more = "", string version = "1.0") => Write($"{id}/mod.json", $$"""{ "id": "{{id}}", "version": "{{version}}"{{(more == "" ? "" : ", " + more)}} }""");

    private ModSet Load(ModOptions? options = null) => ModSet.Load(ContentFolders.Root, (options ?? new()) with { Folder = _mods },
        content => ContentFolders.Using(content, () => ContentCheck.Run(content)));

    private static string[] Loaded(ModSet set) => [.. set.Mods.Where(m => m.Loaded).Select(m => m.Id)];
    private static ModProblem? ProblemOf(ModSet set, string id) => set.Mods.Single(m => m.Id == id).Problem;

    private static BlockRegistry RegistryOf(ModSet set)
    {
        var registry = new BlockRegistry();
        ContentFolders.Using(set.Content, () => registry.InitializeHeadless(ContentFolders.Root));
        return registry;
    }

    [Theory]
    [InlineData("1.2", null, "1.2.0", true)]
    [InlineData("1.2", null, "1.10", true)]
    [InlineData("1.2", null, "1.1.9", false)]
    [InlineData(null, "1.9", "1.9.5", true)]
    [InlineData(null, "1.9", "1.10", false)]
    [InlineData("1.2", "2", "2.7", true)]
    [InlineData("1.2", "2.0", "2.1", false)]
    public void AVersionRangeHasALowestAndAHighestVersion(string? min, string? max, string version, bool fits)
    {
        ModVersion? Of(string? text) => text == null ? null : new ModVersion(text);
        Assert.Equal(fits, new VersionRange(Of(min), Of(max)).Contains(new ModVersion(version)));
    }

    [Fact]
    public void ModsLoadAfterTheOnesTheyNameAndOtherwiseInThePlayersOrder()
    {
        Mod("aa", "\"requires\": { \"cc\": \"1.0\" }");
        Mod("bb", "\"optional\": { \"dd\": {}, \"nobody\": \"3\" }");
        Mod("cc");
        Mod("dd");
        Assert.Equal(["cc", "aa", "dd", "bb"], Loaded(Load()));
        var set = Load(new(Order: ["bb", "dd", "aa", "cc"]));
        Assert.Equal(["dd", "bb", "cc", "aa"], Loaded(set));
        Assert.Null(set.Moved("bb", -1)); // it wants to come after dd
        Assert.Equal(["dd", "cc", "bb", "aa"], set.Moved("cc", -1));
        Assert.Equal(["dd", "cc", "bb", "aa"], Loaded(Load(new(Order: set.Moved("cc", -1)))));
        Assert.Null(set.Moved("aa", 1));
    }

    [Fact]
    public void TheGameIsAPackWithAVersionThatModsCanAskFor()
    {
        Mod("fits", "\"requires\": { \"core\": { \"min\": \"0.12\" } }");
        Mod("too_new", "\"optional\": { \"core\": \"999\" }");
        Mod("needs_it", "\"requires\": { \"too_new\": {} }");
        Write("fake/mod.json", "{ \"id\": \"core\", \"version\": \"1\" }");
        var set = Load();
        Assert.Equal(["fits"], Loaded(set));
        Assert.Equal(["core", "≥ 999", set.GameVersion.Text], ProblemOf(set, "too_new")!.Args);
        Assert.Equal(ModProblemKind.NotLoaded, ProblemOf(set, "needs_it")!.Kind);
        Assert.Contains("belongs to the game", ProblemOf(set, "fake")!.Args[0]);
    }

    [Fact]
    public void MapsOfATextureCountOnlyWithThePictureTheyWerePaintedFor()
    {
        string stone = Path.Combine(ContentFolders.Root, "Core", "Textures", "stone.png");
        void Picture(string path) { Write(path, ""); File.Copy(stone, Path.Combine(_mods, path), overwrite: true); }
        Mod("base");
        Write("base/Blocks/ruby.json", "{ \"textures\": { \"sides\": \"base:ruby\" } }");
        foreach (string file in new[] { "Textures/ruby", "Materials/ruby_normal", "Materials/ruby_height" }) Picture($"base/{file}.png");
        var maps = MapsOf(Load(), "base:ruby");
        Assert.EndsWith("ruby_normal.png", maps.Normal);
        Assert.EndsWith("ruby_height.png", maps.Height);
        Assert.Null(maps.Specular);

        // Another picture without maps is plain; the maps that come with it count.
        Mod("paint", "\"side\": \"client\", \"requires\": { \"base\": {} }");
        Picture("paint/Changes/base/Textures/ruby.png");
        Assert.Equal(default, MapsOf(Load(), "base:ruby"));
        Picture("paint/Changes/base/Materials/ruby_height.png");
        maps = MapsOf(Load(), "base:ruby");
        Assert.Contains("paint", maps.Height);
        Assert.Null(maps.Normal);

        Mod("typo");
        Picture("typo/Materials/nothing_height.png");
        Assert.Contains("belongs to no texture", string.Join(' ', ProblemOf(Load(), "typo")!.Args));

        static TextureMaps MapsOf(ModSet set, string block)
        {
            Assert.All(set.Mods, mod => Assert.Null(mod.Problem));
            var registry = RegistryOf(set);
            return registry.TextureMaps[registry.Get(registry.GetBlockId(block), BlockRegistry.Front)];
        }
    }

    [Fact]
    public void ModsSwitchOffFeaturesOfTheGameAndOfModsTheyName()
    {
        Mod("aa", "\"withoutFeatures\": [\"core:fishing\"]");
        Mod("bb", "\"optional\": { \"aa\": {} }, \"withoutFeatures\": [\"core:fishing\", \"aa:dance\"]");
        Mod("off", "\"withoutFeatures\": [\"core:birds\"]");
        Mod("stranger", "\"withoutFeatures\": [\"aa:dance\"]");
        var set = Load(new(Disabled: ["off"]));
        Assert.Equal(["core:fishing", "aa:dance"], set.RemovedFeatures);
        Assert.Contains("withoutFeatures", ProblemOf(set, "stranger")!.Args[0]);
    }

    [Fact]
    public void ModsThatCannotLoadSayWhyAndTheRestLoads()
    {
        Mod("good");
        Mod("needs_new", "\"requires\": { \"good\": { \"min\": \"2\" } }");
        Mod("needs_old", "\"optional\": { \"good\": { \"max\": \"0.9\" } }");
        Mod("needs_none", "\"requires\": { \"absent\": { \"min\": \"1\", \"max\": \"2\" } }");
        Mod("needs_that", "\"requires\": { \"needs_none\": {} }");
        Mod("circle_a", "\"requires\": { \"circle_b\": {} }");
        Mod("circle_b", "\"optional\": { \"circle_a\": {} }");
        Mod("off");
        Mod("needs_off", "\"requires\": { \"off\": {} }");
        Write("twin/mod.json", "{ \"id\": \"good\", \"version\": \"1\" }");
        Write("nothing/readme.txt", "");
        Write("typo/mod.json", "{ \"id\": \"typo\", \"version\": \"1\", \"require\": {} }");
        var set = Load(new(Disabled: ["off"]));
        Assert.Equal(["good"], Loaded(set));
        Assert.Equal(ModProblemKind.WrongVersion, ProblemOf(set, "needs_new")!.Kind);
        Assert.Equal(["good", "≤ 0.9", "1.0"], ProblemOf(set, "needs_old")!.Args);
        Assert.Equal(["absent", "1 – 2"], ProblemOf(set, "needs_none")!.Args);
        Assert.Equal(ModProblemKind.NotLoaded, ProblemOf(set, "needs_that")!.Kind);
        Assert.Equal(ModProblemKind.Circle, ProblemOf(set, "circle_a")!.Kind);
        Assert.Equal(ModProblemKind.Circle, ProblemOf(set, "circle_b")!.Kind);
        Assert.Equal(ModProblemKind.NotLoaded, ProblemOf(set, "needs_off")!.Kind);
        Assert.Null(ProblemOf(set, "off"));
        Assert.Contains(set.Mods, m => m.Problem?.Kind == ModProblemKind.Duplicate);
        Assert.Contains("missing", ProblemOf(set, "nothing")!.Args[0]);
        Assert.Contains("require", ProblemOf(set, "typo")!.Args[0]);
    }

    [Fact]
    public void AModWithAMistakeIsLeftOutTogetherWithThoseThatNeedIt()
    {
        const string block = "{ \"textures\": { \"sides\": \"core:stone\" } }";
        Mod("aa");
        Write("aa/Blocks/fine.json", block);
        Mod("bad_recipe");
        Write("bad_recipe/Recipes/r.json", "[ { \"output\": ");
        Mod("bad_picture");
        Write("bad_picture/Textures/p.png", "no picture");
        Mod("bad_block");
        Write("bad_block/Blocks/b.json", "{ \"textures\": { \"sides\": \"bad_block:absent\" } }");
        Mod("no_stone");
        Write("no_stone/Changes/core/Blocks/stone.json", "{ \"remove\": true }");
        Mod("stranger");
        Write("stranger/Changes/aa/Blocks/fine.json", "{ \"name\": \"x\" }");
        Mod("zz", "\"requires\": { \"bad_block\": {} }");
        var set = Load();
        Assert.Equal(["aa"], Loaded(set));
        foreach (string id in new[] { "bad_recipe", "bad_picture", "bad_block", "no_stone", "stranger" }) Assert.Equal(ModProblemKind.Broken, ProblemOf(set, id)!.Kind);
        Assert.Contains("Recipes/r.json", ProblemOf(set, "bad_recipe")!.Args[0]);
        Assert.Contains("must name 'aa'", ProblemOf(set, "stranger")!.Args[0]);
        Assert.Contains("stone", ProblemOf(set, "no_stone")!.Args[0]);
        Assert.Equal(ModProblemKind.NotLoaded, ProblemOf(set, "zz")!.Kind);
        Assert.True(RegistryOf(set).TryGetBlockId("aa:fine", out _));
    }

    [Fact]
    public void OnlyModsThatDoNotNameEachOtherContradictEachOther()
    {
        Mod("aa");
        Write("aa/Changes/core/Blocks/stone.json", "{ \"Properties\": { \"hardness\": 5, \"sound\": \"wood\" } }");
        Mod("bb");
        Write("bb/Changes/core/Blocks/stone.json", "{ \"properties\": { \"Hardness\": 7 }, \"name\": \"Rock\" }");
        Mod("cc", "\"requires\": { \"aa\": {}, \"bb\": {} }");
        Write("cc/Changes/core/Blocks/stone.json", "{ \"properties\": { \"sound\": \"snow\" } }");
        Mod("dd", "\"requires\": { \"cc\": {} }");
        Write("dd/Changes/core/Blocks/stone.json", "{ \"properties\": { \"sound\": \"leaves\" } }");
        var set = Load();
        var registry = RegistryOf(set);
        ushort stone = registry.GetBlockId("core:stone");
        Assert.Equal((7f, "leaves"), (registry.GetHardness(stone), registry.GetSoundMaterial(stone)));
        Assert.Equal([new ModConflict("core:stone properties/hardness", "aa", "bb")], set.Content.Conflicts);
        Assert.Equal(5, RegistryOf(Load(new(Order: ["bb", "aa"]))).GetHardness(stone));
    }

    [Fact]
    public void ARemovedBlockLeavesNoLooseEnds()
    {
        Mod("aa");
        Write("aa/Changes/core/Blocks/wheat_seeds.json", "{ \"remove\": true }");
        Write("aa/Changes/core/Blocks/wood_planks.json", "{ \"remove\": true }");
        Write("aa/Changes/core/Blocks/lantern.json", "{ \"remove\": true }");
        var set = Load();
        Assert.Equal(["aa"], Loaded(set));
        var registry = RegistryOf(set);
        Assert.False(registry.TryGetBlockId("core:wheat_seeds", out _));
        Assert.False(registry.TryGetBlockId("core:wood_planks_slab", out _));
        ContentFolders.Using(set.Content, () => Assert.DoesNotContain(Crafting.Resolve(name => registry.TryGetBlockId(name, out ushort id) ? id : null), r => r.Output == 0));
        // Houses and caverns stay, with a gap.
        ContentFolders.Using(set.Content, () =>
        {
            Assert.Equal(StructureDefinition.Shipped.Count, Structure.Resolve(StructureDefinition.Shipped, registry).Count);
            Assert.Equal(CavernDefinition.Shipped.Count, Cavern.Resolve(CavernDefinition.Shipped, registry).Count);
        });
        // The same change to a file that is not there does no harm, but is told.
        Write("aa/Changes/core/Blocks/no_such_block.json", "{ \"name\": \"x\" }");
        Assert.Contains("no_such_block", Assert.Single(Load().Mods[0].Warnings));
    }

    [Fact]
    public void TheExamplesInTheDocsWork()
    {
        string examples = Path.Combine(AppContext.BaseDirectory, "ExampleMods");
        ModSet Set(ModOptions options) => ModSet.Load(ContentFolders.Root, options with { Folder = examples }, content => ContentFolders.Using(content, () => ContentCheck.Run(content)));
        var set = Set(new());
        Assert.All(set.Mods, m => Assert.True(m.Loaded && m.Warnings.Count == 0, $"{m.Id}: {m.Problem} {string.Join(";", m.Warnings)}"));
        Assert.Equal(["gems", "gems_plus", "miners_log", "welcome"], Loaded(set));
        Assert.Empty(set.Content.Conflicts);
        var registry = RegistryOf(set);
        ushort ore = registry.GetBlockId("gems:ruby_ore"), lamp = registry.GetBlockId("gems:ruby_lamp");
        Assert.Equal((1.5f, true, true), (registry.GetHardness(ore), registry.HasTag(ore, "tag:heat"), registry.HasTag(ore, "tag:mineable_pickaxe")));
        Assert.Equal(15, registry.GetLightEmission(lamp));
        Assert.False(registry.TryGetBlockId("core:lantern", out _));
        ContentFolders.Using(set.Content, () => Assert.Equal(4, Crafting.Definitions.Single(r => r.Output == "gems:ruby_lamp").Count));
        // Alone, Gems is as its author made it.
        var alone = RegistryOf(Set(new(Disabled: ["gems_plus"])));
        Assert.Equal(12, alone.GetLightEmission(alone.GetBlockId("gems:ruby_lamp")));

        // A player's choice for a setting reaches the block file, and the other side of a server.
        string choices = Path.Combine(_mods, "choices");
        var gems = set.Mods[0].Settings;
        Assert.False(gems.Set("veins", 9));
        Assert.True(gems.Set("veins", 3.6));
        gems.SaveChoices(Path.Combine(choices, "gems.json"));
        var chosen = Set(new(SettingsFolder: choices));
        Assert.Equal(3.5f, RegistryOf(chosen).Ores.Single(o => o.BlockId == ore).VeinsPerChunk);
        Assert.Equal("gems 1.2.0 (veins=3.5)\ngems_plus 1.0.0", chosen.SharedMods);
        Assert.Equal("gems 1.2.0\ngems_plus 1.0.0", Set(new()).SharedMods);
    }

    [Fact]
    public void ChosenSettingsAreSavedAndCountOnceTheModsAreLoadedAgain()
    {
        string settings = Path.Combine(_mods, ".settings");
        Mod("aa");
        Write("aa/settings.json", """
            { "hard": { "type": "number", "default": 2, "min": 1, "max": 5 }, "loud": { "type": "bool", "default": false },
              "voice": { "type": "choice", "choices": ["wood", "snow"], "default": "wood" }, "name": { "type": "text", "default": "Block" } }
            """);
        Write("aa/Blocks/b.json", """
            { "name": { "setting": "name" }, "textures": { "sides": "core:stone" }, "properties": { "hardness": { "setting": "hard" }, "sound": { "setting": "voice" }, "falls": { "setting": "loud" } } }
            """);
        var before = Load(new(SettingsFolder: settings));
        var mod = before.Mods[0];
        Assert.True(mod.Settings.Set("hard", 4) && mod.Settings.Set("loud", true) && mod.Settings.Set("voice", "snow") && mod.Settings.Set("name", "Mine"));
        Assert.False(mod.Settings.Set("hard", 6) || mod.Settings.Set("voice", "metal") || mod.Settings.Set("loud", 1) || mod.Settings.Set("other", 1));
        Assert.True(before.TrySaveSettings(mod));
        (float, string, string?) Block(ModSet set)
        {
            var registry = RegistryOf(set);
            ushort id = registry.GetBlockId("aa:b");
            return (registry.GetHardness(id), registry.GetSoundMaterial(id), registry.GetDisplayName(id));
        }
        Assert.Equal((2, "wood", "Block"), Block(before));
        var after = Load(new(SettingsFolder: settings));
        Assert.Equal((4, "snow", "Mine"), Block(after));
        Assert.True(after.Mods[0].Settings.IsChosen("hard"));
        // Back to the defaults.
        foreach (var setting in after.Mods[0].Settings.All) after.Mods[0].Settings.Set(setting.Key, null);
        Assert.True(after.TrySaveSettings(after.Mods[0]));
        Assert.Equal((2, "wood", "Block"), Block(Load(new(SettingsFolder: settings))));
    }

    [Fact]
    public void AModForOneSideCannotChangeWhatBothSidesMustAgreeOn()
    {
        Mod("looks", "\"side\": \"client\"");
        Write("looks/Changes/core/Blocks/stone.json", "{ \"name\": \"Rock\", \"properties\": { \"smoothness\": 0.5 } }");
        Mod("cheat", "\"side\": \"client\"");
        Write("cheat/Changes/core/Blocks/stone.json", "{ \"properties\": { \"isSolid\": false } }");
        Mod("cooks", "\"side\": \"server\"");
        Write("cooks/Smelting/s.json", "[ { \"input\": \"core:dirt\", \"output\": \"core:stone\" } ]");
        Mod("builds", "\"side\": \"server\"");
        Write("builds/Blocks/b.json", "{ \"textures\": { \"sides\": \"core:stone\" } }");
        Mod("shared");
        var set = Load();
        Assert.Equal(["cooks", "looks", "shared"], Loaded(set));
        Assert.Equal("shared 1.0", set.SharedMods);
        var server = Load(new(DedicatedServer: true));
        Assert.Equal(["cooks", "shared"], Loaded(server));
        Assert.Null(ProblemOf(server, "looks"));
        Assert.Equal(BlockManifest.From(RegistryOf(server)).Fingerprint, BlockManifest.From(RegistryOf(set)).Fingerprint);
    }

    [Fact]
    public void BlocksAndItemsOfAMissingModComeBackWithIt()
    {
        Mod("aa");
        Write("aa/Blocks/brick.json", "{ \"textures\": { \"sides\": \"core:stone\" } }");
        var with = RegistryOf(Load());
        var without = RegistryOf(Load(new(Disabled: ["aa"])));
        ushort placeholder = without.GetRoleBlock(BlockRoles.Placeholder), stone = without.GetBlockId("core:stone");
        string folder = Path.Combine(_mods, "world");
        var at = new ChunkCoord(0, 0, 0, 0);
        void Edit(BlockRegistry registry, Action<ChunkData> edit)
        {
            using var store = new ChunkStore(folder, registry);
            var chunk = store.TryLoad(at) ?? new ChunkData(at);
            edit(chunk);
            store.Save(chunk);
            // Also from memory, before it is written.
            edit(store.TryLoad(at)!);
        }
        Edit(with, chunk => { for (int x = 0; x < 4; x++) chunk.SetBlock(x, 0, 0, with.GetBlockId("aa:brick")); });
        Edit(without, chunk =>
        {
            if (chunk.GetBlock(1, 0, 0) != stone) Assert.Equal(placeholder, chunk.GetBlock(1, 0, 0));
            Assert.Equal(placeholder, chunk.GetBlock(0, 0, 0));
            chunk.SetBlock(1, 0, 0, stone);
            chunk.SetBlock(2, 0, 0, 0);
        });
        using (var store = new ChunkStore(folder, with))
        {
            var chunk = store.TryLoad(at)!;
            Assert.Equal(["aa:brick", "core:stone", "core:air", "aa:brick", "core:air"], Enumerable.Range(0, 5).Select(x => with.GetBlockName(chunk.GetBlock(x, 0, 0))));
        }

        static Func<string, ushort?> Ids(BlockRegistry registry) => name => registry.TryGetBlockId(name, out ushort id) ? id : null;
        var inventory = Inventory.ForPlayer();
        inventory.LoadStacks([new(3, "aa:brick", 5), new(4, "core:stone", 2)], Ids(without));
        Assert.Equal([(stone, 2)], inventory.Items);
        var saved = inventory.ToStacks(without.GetBlockName);
        inventory.LoadStacks(saved, Ids(with));
        Assert.Equal(new ItemStack(with.GetBlockId("aa:brick"), 5), inventory.Slots[3]);
        var chest = new Inventory();
        chest.LoadStacks([new(2, "aa:brick", 7)], Ids(without));
        Assert.Equal([new SavedStack(2, "aa:brick", 7)], chest.ToStacks(without.GetBlockName));
    }

    [Fact]
    public void TwoSidesTellWhichModsDiffer()
    {
        var difference = ModDifference.Between("gems 1.2\nmore 1.0\nsame 1", "extra 3\ngems 1.1\nsame 1");
        Assert.Equal(new ModDifference("gems 1.2, more 1.0", "extra 3"), ModDifference.FromDetail(difference.ToDetail()));
        string many = string.Join('\n', Enumerable.Range(0, 200).Select(i => $"mod_{i} 1.0"));
        Assert.True(ModDifference.Between(many, "").ToDetail().Length <= Protocol.MaxDetailLength);
    }

    [Fact]
    public void ListsAreChangedEntryByEntry()
    {
        var missed = new List<string>();
        var changed = JsonChanges.Apply(JsonNode.Parse("[1, {\"id\":1,\"b\":2}, {\"id\":1,\"b\":3}, 4]"),
            JsonNode.Parse("{\"remove\":[4, 9],\"change\":[{\"match\":{\"ID\":1,\"b\":3},\"set\":{\"b\":null,\"c\":[5]}}],\"add\":[6]}"), new((_, _) => { }, missed.Add));
        Assert.Equal("[1,{\"id\":1,\"b\":2},{\"id\":1,\"c\":[5]},6]", changed.ToJsonString());
        Assert.Equal(["9"], missed);
    }
}
