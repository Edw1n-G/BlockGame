using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

/// <summary>Fruit taken off a living tree: gone at once, back later, the same after saving and for other players.</summary>
public class FruitPickingTests
{
    private static readonly IReadOnlyList<TreeSpecies> Species = TreeSpecies.LoadAll();
    private static readonly TreeSpecies Oak = Species.First(s => s.Name == "oak");

    private sealed class Meadow : IForestTerrain
    {
        public ushort? BlockIfLoaded(int x, int y, int z) => y < 10 ? (ushort)1 : (ushort)0;
        public bool IsSoil(ushort block) => block == 1;
        public bool IsSolid(ushort block) => block == 1;
        public bool IsFluid(ushort block) => false;
    }

    // One full-grown oak with several apples at (3, 10, 3).
    private static Forest OakForest()
    {
        uint seed = Enumerable.Range(1, 50).Select(s => (uint)s).First(s => TreeSkeleton.Grow(Oak, s, 1).Fruits.Count > 3);
        GeneratedPlant[] plants = [new(3, 10, 3, Oak, seed, 1)];
        return new Forest(Species, (_, _) => Biome.Meadow, new Meadow(), t => t == VegetationTile.Of(3, 9, 3) ? plants : []);
    }

    private static void Pass(Forest forest, float seconds) => forest.Update(new Vector3(3, 12, 3), 40, 64, seconds);
    private static Tree TheOak(Forest forest) => forest.Nearby(3, 10, 3, 0).Single();

    [Fact]
    public void APickedFruitIsGoneAloneAndComesBack()
    {
        var forest = OakForest();
        Pass(forest, 1);
        var tree = TheOak(forest);
        var before = tree.Skeleton;
        int changes = 0;
        forest.RegionChanged += _ => changes++;

        Assert.True(forest.Pick(tree, before.Fruits[1].Hash));
        Assert.False(forest.Pick(tree, before.Fruits[1].Hash));
        Assert.Equal(1, changes);
        Assert.Equal(before.Fruits.Where((_, i) => i != 1), tree.Skeleton.Fruits);
        Assert.Equal(before.Leaves.Count, tree.Skeleton.Leaves.Count);

        Pass(forest, Forest.FruitSeconds - 5);
        Assert.Equal(before.Fruits.Count - 1, tree.Skeleton.Fruits.Count);
        Pass(forest, 6);
        Assert.Equal(before.Fruits.Select(f => f.Hash), tree.Skeleton.Fruits.Select(f => f.Hash));
    }

    [Fact]
    public void SavingKeepsWhatIsPickedAndHowLongItNeeds()
    {
        string dir = Directory.CreateTempSubdirectory("ec-fruit-").FullName;
        try
        {
            var forest = OakForest();
            Pass(forest, 1);
            int all = TheOak(forest).Skeleton.Fruits.Count;
            forest.Pick(TheOak(forest), TheOak(forest).Skeleton.Fruits[0].Hash);
            Pass(forest, 400);
            // The way the autosave does it.
            using (var store = new ChunkStore(dir, new BlockRegistry())) SafeFile.WriteLater(store.Enqueue, () => ForestStore.Save(forest, dir));

            var loaded = OakForest();
            Assert.True(ForestStore.TryLoad(loaded, dir));
            Pass(loaded, 150);
            Assert.Equal(all - 1, TheOak(loaded).Skeleton.Fruits.Count);
            Pass(loaded, 60);
            Assert.Equal(all, TheOak(loaded).Skeleton.Fruits.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ForestsSavedWithoutPickedFruitAreStillRead()
    {
        string dir = Directory.CreateTempSubdirectory("ec-fruit-").FullName;
        try
        {
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, ForestStore.FileName))))
            {
                // Version 2: no planted tiles, no old columns, one region with two trees, one of them trimmed.
                w.Write(0x52544345); w.Write(2); w.Write(1); w.Write("oak"); w.Write(0); w.Write(0); w.Write(1); w.Write(2);
                w.Write(3); w.Write(10); w.Write(3); w.Write((ushort)0); w.Write(77u); w.Write(0.8f); w.Write((ushort)1); w.Write(5u);
                w.Write(9); w.Write(10); w.Write(9); w.Write((ushort)0); w.Write(78u); w.Write(0.7f); w.Write((ushort)0);
            }
            var forest = new Forest(Species, (_, _) => Biome.Meadow, new Meadow());
            Assert.True(ForestStore.TryLoad(forest, dir));
            Assert.Equal(2, forest.TreeCount);
            Assert.Equal([5u], TheOak(forest).Removed);
            Assert.Equal(78u, forest.Nearby(9, 10, 9, 0).Single().Seed);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void WhatOthersPickedAppliesToTreesPlacedLater()
    {
        var known = OakForest();
        Pass(known, 1);
        var fruits = TheOak(known).Skeleton.Fruits;

        var forest = OakForest();
        forest.ApplyPick(3, 10, 3, fruits[0].Hash, back: false);
        forest.ApplyPick(3, 10, 3, fruits[1].Hash, back: false);
        forest.ApplyPick(3, 10, 3, fruits[1].Hash, back: true);
        Pass(forest, 1);
        Assert.Equal(fruits.Skip(1), TheOak(forest).Skeleton.Fruits);
        forest.ApplyPick(3, 10, 3, fruits[0].Hash, back: true);
        Assert.Equal(fruits, TheOak(forest).Skeleton.Fruits);
    }

    [Fact]
    public void ARayAtAFruitFindsIt()
    {
        var tree = TreeSkeleton.Grow(Oak, Enumerable.Range(1, 50).Select(s => (uint)s).First(s => TreeSkeleton.Grow(Oak, s, 1).Fruits.Count > 3), 1);
        foreach (var fruit in tree.Fruits)
        {
            // Close enough that no other fruit hangs in between.
            var from = fruit.Center - Vector3.UnitY * 0.4f;
            Assert.Equal(fruit, tree.FruitAlong(from, Vector3.UnitY, 3, out float distance));
            Assert.Equal(0.4f, distance, 3);
            Assert.True(tree.Raycast(from, Vector3.UnitY, 3, out float hit, out _) && hit <= 0.401f);
        }
        Assert.Null(tree.FruitAlong(new Vector3(0, tree.Height + 3, 0), Vector3.UnitY, 5, out _));
    }
}
