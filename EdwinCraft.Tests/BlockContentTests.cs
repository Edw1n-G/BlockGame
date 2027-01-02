using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Tests;

/// <summary>Block behaviour and engine roles come from the block files, not from block names in code.</summary>
[Collection("ProcessWide")]
public sealed class BlockContentTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("block-content-");

    [Fact]
    public void EveryRoleNamesAnExistingBlockInTheShippedContent()
    {
        using var session = new EngineSession(new GameSettings());
        foreach (string role in BlockRoles.All)
            Assert.True(session.BlockRegistry.GetRoleBlock(role) != 0, role);
        Assert.Equal(session.BlockRegistry.GetBlockId("core:tree_log"), session.BlockRegistry.GetRoleBlock(BlockRoles.Log));
    }

    [Fact]
    public void ShippedBlocksCarryTheirBehaviour()
    {
        using var session = new EngineSession(new GameSettings());
        var r = session.BlockRegistry;
        ushort Id(string name) => r.GetBlockId(name);
        Assert.False(r.IsSolid(Id("core:water")));
        Assert.True(r.IsSolid(Id("core:tree_leaves")));
        Assert.False(r.IsSolid(0));
        Assert.True(r.IsTransparent(Id("core:water")) && r.IsTransparent(Id("core:tree_leaves")));
        Assert.False(r.IsTransparent(Id("core:stone")));
        Assert.Equal("wood", r.GetSoundMaterial(Id("core:wood_planks")));
        Assert.Null(r.GetSoundMaterial(Id("core:grass")));
        Assert.Equal(Id("core:grass"), r.FirstWithTint("grass"));
        Assert.Equal(Id("core:tree_leaves"), r.FirstWithTint("leaves"));
        Assert.Equal("Blätter", r.GetDisplayName(Id("core:tree_leaves")));
    }

    [Fact]
    public void RolesFileIsNotABlockAndALaterNamespaceCanReassignARole()
    {
        Write("Core/Textures/a.png", "");
        Write("Core/Blocks/stone.json", "{\"textures\":{\"sides\":\"core:a\"}}");
        Write("Core/Blocks/roles.json", "// comment\n{\"stone\":\"core:stone\",\"log\":\"core:missing\",}");
        Write("Mod/Blocks/granite.json", "{\"textures\":{\"sides\":\"core:a\"}}");
        Write("Mod/Blocks/roles.json", "{\"stone\":\"mod:granite\"}");
        var registry = new BlockRegistry();
        registry.InitializeHeadless(_root.FullName);
        Assert.False(registry.TryGetBlockId("core:roles", out _));
        Assert.Equal(registry.GetBlockId("mod:granite"), registry.GetRoleBlock(BlockRoles.Stone));
        Assert.Equal(0, registry.GetRoleBlock(BlockRoles.Log)); // unknown block: feature off
        Assert.Throws<InvalidDataException>(() => registry.RequireRoleBlock(BlockRoles.Dirt));
    }

    [Fact]
    public void UnknownTexturesFailWithBlockFaceAndFile()
    {
        Write("Core/Textures/a.png", "");
        string path = Write("Core/Blocks/stone.json", "{\"textures\":{\"sides\":\"core:a\",\"top\":\"core:typo\"}}");
        var registry = new BlockRegistry();
        var error = Assert.Throws<InvalidDataException>(() => registry.InitializeHeadless(_root.FullName));
        Assert.Contains("core:typo", error.Message);
        Assert.Contains("top", error.Message);
        Assert.Contains(path, error.Message);
    }

    [Fact]
    public void ScrollAndWobbleMakeAnimatedTextureLayers()
    {
        using (var session = new EngineSession(new GameSettings()))
        {
            var r = session.BlockRegistry;
            var water = Assert.Single(r.TextureAnimations(), a => a.Layer == r.Get(r.GetBlockId("core:water"), BlockDefinitionLoader.Top));
            Assert.True(water.Scroll != default && water.Wobble > 0);
            Assert.DoesNotContain(r.TextureAnimations(), a => a.Layer == r.Get(r.GetBlockId("core:stone"), BlockDefinitionLoader.Top));
        }
        Write("Core/Textures/a.png", "");
        Write("Core/Textures/b.png", "");
        Write("Core/Blocks/goo.json", "{\"properties\":{\"scroll\":[0.5,0],\"wobble\":9},\"textures\":{\"sides\":\"core:b\"}}");
        Write("Core/Blocks/stone.json", "{\"textures\":{\"sides\":\"core:a\"}}");
        var registry = new BlockRegistry();
        registry.InitializeHeadless(_root.FullName);
        var goo = Assert.Single(registry.TextureAnimations());
        Assert.Equal(registry.Get(registry.GetBlockId("core:goo"), BlockDefinitionLoader.Top), goo.Layer);
        Assert.Equal(new System.Numerics.Vector2(0.5f, 0), goo.Scroll);
        Assert.Equal(BlockRegistry.MaxWobble, goo.Wobble); // clamped
        // A scroll needs exactly two numbers.
        Write("Core/Blocks/goo.json", "{\"properties\":{\"scroll\":[1]},\"textures\":{\"sides\":\"core:b\"}}");
        Assert.Throws<InvalidDataException>(() => new BlockRegistry().InitializeHeadless(_root.FullName));
    }

    [Fact]
    public void FluidsAreNeverSolidEvenIfTheFileSaysSo()
    {
        Write("Core/Textures/a.png", "");
        Write("Core/Blocks/lava.json", "{\"tags\":[\"tag:fluid\"],\"properties\":{\"isSolid\":true},\"textures\":{\"sides\":\"core:a\"}}");
        var registry = new BlockRegistry();
        registry.InitializeHeadless(_root.FullName);
        Assert.False(registry.IsSolid(registry.GetBlockId("core:lava")));
    }

    [Fact]
    public void RecipesLoadFromJsonAndRejectBrokenEntries()
    {
        Write("Core/Recipes/a.json", "[{\"output\":\"core:Planks\",\"count\":4,\"inputs\":{\"core:log\":1}}]");
        var loaded = Crafting.Load(_root.FullName);
        Assert.Single(loaded);
        Assert.Equal(("core:planks", 4), (loaded[0].Output, loaded[0].Count));
        Assert.Equal([("core:log", 1)], loaded[0].Inputs);
        Write("Core/Recipes/b.json", "[{\"output\":\"core:x\",\"inputs\":{}}]");
        Assert.Throws<InvalidDataException>(() => Crafting.Load(_root.FullName));
    }

    [Fact]
    public void ShippedRecipesAllResolve()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        Assert.Equal(Crafting.Definitions.Count,
            Crafting.Resolve(name => registry.TryGetBlockId(name, out ushort id) ? id : null).Count);
    }

    [Fact]
    public void EveryBlockCanBeFoundOrCrafted()
    {
        using var session = new EngineSession(new GameSettings());
        var registry = session.BlockRegistry;
        // What a new world holds: the blocks with a job in it (a bed and lava are not lying around) the ores and the fruit of its trees.
        var had = BlockRoles.All.Where(role => role is not (BlockRoles.Bed or BlockRoles.Lava or BlockRoles.Water or BlockRoles.Furnace or BlockRoles.FurnaceLit or BlockRoles.FishingRod or BlockRoles.Placeholder))
            .Select(role => registry.GetBlockName(registry.GetRoleBlock(role))!).ToHashSet();
        had.UnionWith(registry.Ores.Select(ore => registry.GetBlockName(ore.BlockId)!));
        // Some ores give what is in them, not themselves.
        had.UnionWith(registry.Ores.Select(ore => registry.GetBlockName(registry.GetGiven(ore.BlockId))!));
        had.UnionWith(EdwinCraft.Core.Vegetation.TreeSpecies.LoadAll().Select(tree => tree.Fruit).Where(fruit => fruit != ""));
        // What fed animals give.
        had.UnionWith(EdwinCraft.Core.Characters.CharacterModel.LoadContent().Values.Select(kind => kind.Npc.Product?.Block).OfType<string>());
        had.UnionWith(EdwinCraft.Core.Terrain.Caverns.CavernDefinition.Shipped.SelectMany(c => c.Growths.SelectMany(g => new[] { g.Block, g.Stem })
            .Append(c.Floor).Append(c.Wall).Append(c.Light).Append(c.Mark)).Where(block => block != ""));
        had.UnionWith(EdwinCraft.Core.Terrain.Generation.BiomeSurfaceDefinition.Shipped.SelectMany(s => s.Layers.Select(l => l.Block).Append(s.Top).Append(s.Patch).Append(s.Under)).Where(block => block != ""));
        // A planet lays the lower halves of its ground on the edges of steps.
        var ground = had.Select(registry.GetBlockId).ToHashSet();
        had.UnionWith(Enumerable.Range(1, registry.BlockCount - 1).Where(id => registry.SlabOf((ushort)id) is { } half && half.Bottom == id && ground.Contains(half.Full)
            && (registry.HasTag(half.Full, "tag:mineable_shovel") || registry.HasTag((ushort)id, "tag:natural_ground"))).Select(id => registry.GetBlockName((ushort)id)!));
        // What blocks give, what grows out of seeds, what a furnace melts and what is made of all that, until nothing new comes.
        var made = Crafting.Definitions.Select(d => (d.Output, Inputs: d.Inputs.Select(i => i.Block).Concat(d.Station is { } station ? [station] : Array.Empty<string>()).ToArray())).Concat(Smelting.Load(registry).Recipes
            .Select(r => (Output: registry.GetBlockName(r.Output)!, Inputs: new[] { registry.GetBlockName(r.Input)!, "core:furnace" }))).ToList();
        for (int before = 0; before != had.Count;)
        {
            before = had.Count;
            foreach (ushort id in had.Select(registry.GetBlockId).ToList())
            {
                foreach (var drop in registry.DropsOf(id) ?? []) had.Add(registry.GetBlockName(drop.Block)!);
                if (registry.GiftOf(id) is { } gift) had.Add(registry.GetBlockName(gift.Block)!);
                if (registry.PlantOf(id) is var plant and not 0) had.Add(registry.GetBlockName(plant)!);
                if (registry.SlowChangeOf(id) is { } next) had.Add(registry.GetBlockName(next.Into)!);
                if (registry.MoistureOf(id) is { } field) had.Add(registry.GetBlockName(field.Wet)!);
            }
            had.UnionWith(made.Where(d => d.Inputs.All(had.Contains)).Select(d => d.Output).ToList());
        }
        if (had.Contains("core:furnace")) had.Add("core:furnace_lit");
        // Water and lava lie in the world, whether or not one can carry them as a block.
        had.UnionWith(Enumerable.Range(1, registry.BlockCount - 1).Where(id => registry.GetBucket((ushort)id) is { } full && had.Contains(registry.GetBlockName(full.Empty)!)).Select(id => registry.GetBlockName((ushort)id)!).ToList());
        had.UnionWith(had.Select(registry.GetBlockId).Where(registry.IsDoor).Select(id => registry.GetBlockName(registry.OtherDoor(id))!).ToList());
        had.UnionWith(had.Select(registry.GetBlockId).Where(id => registry.SlabOf(id) != null).Select(id => registry.GetBlockName(registry.SlabOf(id)!.Value.Top)!).ToList());
        had.UnionWith(Enumerable.Range(1, registry.BlockCount - 1).Where(id => registry.StairsOf((ushort)id) is { } stairs && had.Contains(registry.GetBlockName(stairs.Item)!)).Select(id => registry.GetBlockName((ushort)id)!).ToList());
        had.UnionWith(Enumerable.Range(1, registry.BlockCount - 1).Where(id => registry.MountOf((ushort)id) is { } mount && had.Contains(registry.GetBlockName(mount.Standing)!)).Select(id => registry.GetBlockName((ushort)id)!).ToList());
        var missing = Enumerable.Range(1, registry.BlockCount - 1).Select(id => registry.GetBlockName((ushort)id)!).Except(had);
        Assert.Equal(["core:lava", registry.GetBlockName(registry.GetRoleBlock(BlockRoles.Placeholder))!], missing);
    }

    private string Write(string relative, string text)
    {
        string path = Path.GetFullPath(Path.Combine(_root.FullName, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => _root.Delete(true);
}
