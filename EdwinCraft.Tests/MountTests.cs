using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Rules;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Structures;
using Silk.NET.Maths;

namespace EdwinCraft.Tests;

/// <summary>Torches and lanterns, which hold on to the block beside them (<see cref="Mount"/>).</summary>
public sealed class MountTests : EngineTestBase
{
    private BlockRegistry Registry => Session.BlockRegistry;
    private ushort Id(string name) => Registry.GetBlockId("core:" + name);
    private Mount Torch => Registry.MountOf(Id("torch"))!.Value;
    private Mount Lantern => Registry.MountOf(Id("lantern"))!.Value;

    /// <summary>A room of air in chunk (0, 0, 0) with one block in its middle, (8, 8, 8).</summary>
    private BlockRules Room(ushort middle)
    {
        var blocks = new ushort[ChunkData.BlockCount];
        blocks[ChunkData.ToIndex(8, 8, 8)] = middle;
        var origin = new ChunkCoord(0, 0, 0, 0);
        Session.ChunkProvider.Chunkdata[origin] = new ChunkData(origin, blocks);
        return Session.Rules;
    }

    private BlockResult Aim(Vector3 from) =>
        Session.Raycaster.CastBlockRay(new(from.X, from.Y, from.Z), new Vector3D<float>(8.5f - from.X, MathF.Min(8.5f, MathF.Max(from.Y, 8.3f)) - from.Y, 8.5f - from.Z), 10);

    private static readonly (Vector3 From, int X, int Y, int Z)[] Sides =
        [(new(8.5f, 12, 8.5f), 0, 1, 0), (new(8.5f, 5, 8.5f), 0, -1, 0), (new(12, 8.5f, 8.5f), 1, 0, 0), (new(5, 8.5f, 8.5f), -1, 0, 0), (new(8.5f, 8.5f, 12), 0, 0, 1), (new(8.5f, 8.5f, 5), 0, 0, -1)];

    [Fact]
    public void EachWayIsABlockWithItsOwnModel_ButOnlyOneThing()
    {
        Assert.Equal(0, Torch.Hanging);
        foreach (var (mount, count) in new[] { (Torch, 5), (Lantern, 6) })
        {
            var all = Enumerable.Range(1, Registry.BlockCount - 1).Select(id => (ushort)id).Where(id => Registry.MountOf(id) == mount).ToList();
            Assert.Equal(count, all.Count);
            Assert.Equal(count, all.Select(id => Registry.Models.Of(id)!.First).Distinct().Count());
            Assert.Equal(count, all.Select(Registry.ShapeOf).Distinct().Count());
            foreach (ushort id in all)
            {
                Assert.Equal(mount.Standing, Session.Rules.ItemOf(id));
                Assert.Equal(Registry.GetLightEmission(mount.Standing), Registry.GetLightEmission(id));
                Assert.Equal(Registry.GetDisplayName(mount.Standing), Registry.GetDisplayName(id));
                Assert.Equal(id, mount.Turned(id, 4));
                var (x, y, z) = mount.HolderOf(id);
                Assert.Equal(id, mount.HeldFrom(x, y, z));
            }
        }
    }

    [Fact]
    public void AModelTouchesTheBlockThatHoldsIt_AndLiesInItsBox()
    {
        foreach (var mount in new[] { Torch, Lantern })
            foreach (ushort id in Enumerable.Range(1, Registry.BlockCount - 1).Select(id => (ushort)id).Where(id => Registry.MountOf(id) == mount))
            {
                // As the graphics card gets them, turned to their wall.
                var entry = Registry.Models.Of(id)!;
                var corners = new List<Vector3>();
                for (int quad = entry.First; quad < entry.First + entry.Count; quad++)
                    for (int corner = 0; corner < 4; corner++)
                    {
                        var words = Registry.Models.Words.Slice(quad * EdwinCraft.Core.Blocks.Models.BlockModels.WordsPerQuad + corner * 4, 3);
                        corners.Add(new(BitConverter.UInt32BitsToSingle(words[0]), BitConverter.UInt32BitsToSingle(words[1]), BitConverter.UInt32BitsToSingle(words[2])));
                    }
                var (x, y, z) = mount.HolderOf(id);
                var holder = new Vector3(x, y, z);
                Assert.Equal(0.5f, corners.Max(c => Vector3.Dot(c - new Vector3(0.5f), holder)), 0.03f);
                var box = BlockShapes.Boxes(Registry.ShapeOf(id))[0];
                Assert.All(corners, c => Assert.True(c.X > box.MinX - 0.01f && c.X < box.MaxX + 0.01f && c.Z > box.MinZ - 0.01f && c.Z < box.MaxZ + 0.01f, $"{Registry.GetBlockName(id)} {c}"));
            }
    }

    [Fact]
    public void ItHoldsOnToTheAimedSide()
    {
        var rules = Room(Stone);
        foreach (var (from, x, y, z) in Sides)
        {
            var hit = Aim(from);
            Assert.Equal((8 + x, 8 + y, 8 + z, Lantern.HeldFrom(-x, -y, -z)), rules.PlacementAt(hit, Lantern.Standing));
            // A torch would burn the ceiling.
            if (y < 0) Assert.Null(rules.PlacementAt(hit, Torch.Standing));
            else Assert.Equal((8 + x, 8 + y, 8 + z, Torch.HeldFrom(-x, -y, -z)), rules.PlacementAt(hit, Torch.Standing));
        }
    }

    [Fact]
    public void WhatIsTooSmallHoldsNothing()
    {
        var rules = Room(Id("stone_slab"));
        Assert.Null(rules.PlacementAt(Aim(new(12, 8.3f, 8.5f)), Torch.Standing)); // The side of a slab.
        Assert.NotNull(rules.PlacementAt(Aim(new(8.5f, 5, 8.5f)), Lantern.Standing)); // From below it is a whole ceiling.
        Session.World.SetBlock(8, 8, 8, Torch.Standing);
        Assert.Null(rules.PlacementAt(Aim(new(8.5f, 12, 8.5f)), Torch.Standing));
        // With ground below, it stands beside the slab instead.
        Session.World.SetBlock(8, 8, 8, Id("stone_slab"));
        Session.World.SetBlock(9, 7, 8, Stone);
        Assert.Equal((9, 8, 8, Torch.Standing), rules.PlacementAt(Aim(new(12, 8.3f, 8.5f)), Torch.Standing));
    }

    [Fact]
    public void ItFallsOffWithItsBlock_IntoTheBackpack()
    {
        var rules = Room(Stone);
        foreach (var (_, x, y, z) in Sides) rules.Place(8 + x, 8 + y, 8 + z, Lantern.HeldFrom(-x, -y, -z));
        // One that stands on another block stays.
        rules.Place(9, 9, 8, Stone);
        rules.Place(9, 10, 8, Torch.Standing);
        var gained = rules.Yield(8, 8, 8);
        Assert.Equal(6, gained.Count(item => item.Block == Lantern.Standing));
        rules.Break(8, 8, 8);
        Assert.All(Sides, side => Assert.Equal(0, Session.World.GetBlockAt(8 + side.X, 8 + side.Y, 8 + side.Z)));
        Assert.Equal(Torch.Standing, Session.World.GetBlockAt(9, 10, 8));
    }

    [Fact]
    public void LanternsInBuildingsHoldOnToSomething_HoweverTheyAreTurned()
    {
        int found = 0;
        foreach (var structure in Structure.Resolve(StructureDefinition.Shipped, Registry))
            for (int turns = 0; turns < 4; turns++)
            {
                var site = new StructureSite(structure, 0, 0, 0, turns, 1);
                for (int x = 0; x < site.SizeX; x++) for (int z = 0; z < site.SizeZ; z++) for (int y = 1; y < structure.Definition.SizeY; y++)
                {
                    int id = site.At(x, y, z);
                    if (id <= 0 || Registry.MountOf((ushort)id) is not { } mount) continue;
                    found++;
                    var (dx, dy, dz) = mount.HolderOf((ushort)id);
                    int holder = x + dx >= 0 && x + dx < site.SizeX && z + dz >= 0 && z + dz < site.SizeZ && y + dy < structure.Definition.SizeY ? site.At(x + dx, y + dy, z + dz) : 0;
                    Assert.True(holder > 0 && Registry.Holds((ushort)holder, -dx, -dy, -dz), $"{structure.Definition.Name}: {Registry.GetBlockName((ushort)id)} at {x} {y} {z}, {turns} turns");
                }
            }
        Assert.True(found > 200);
    }

    [Fact]
    public void OnlyTheFlameShinesAndMoves()
    {
        var glow = Registry.LayerGlow();
        float Glow(string texture) => glow[Registry.TextureLayer("core:" + texture)];
        Assert.Equal((0f, 0f, 0f), (Glow("torch_wood"), Glow("torch_cloth"), Glow("lantern_iron")));
        Assert.Equal((12 / 15f, 14 / 15f), (Glow("torch_flame"), Glow("lantern_light")));
        var moving = Registry.TextureAnimations().Select(a => (int)a.Layer).ToList();
        Assert.Contains(Registry.TextureLayer("core:torch_ember"), moving);
        Assert.DoesNotContain(Registry.TextureLayer("core:torch_wood"), moving);
        Assert.True(moving.Count <= EdwinCraft.Graphics.ShaderManager.MaxTextureAnimations);
    }
}
