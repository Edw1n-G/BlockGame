using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Vegetation;

namespace EdwinCraft.Tests;

public class NaturalTreeTests
{
    private static readonly IReadOnlyList<TreeSpecies> Species = TreeSpecies.LoadAll(EdwinCraft.Core.Blocks.BlockRegistry.ResolveContentRoot());

    private static TreeSpecies Get(string name) => Species.Single(s => s.Name == name);

    [Fact]
    public void ContentHasBroadleafAndConiferSpecies()
    {
        Assert.Contains(Species, s => s.Form == TreeForm.Broadleaf);
        Assert.Contains(Species, s => s.Form == TreeForm.Conifer);
        Assert.All(Species.Where(s => s.Layer == TreeLayer.Tree), s => Assert.InRange(s.Height, 8, 40));
        Assert.All(Species.Where(s => s.Layer == TreeLayer.Shrub), s => Assert.InRange(s.Height, 0.5f, 4));
        Assert.Contains(Species, s => s.Layer == TreeLayer.Shrub);
    }

    [Fact]
    public void SameSeedAndStageGiveTheSameTree()
    {
        var a = TreeSkeleton.Grow(Get("oak"), 42, 0.8f);
        var b = TreeSkeleton.Grow(Get("oak"), 42, 0.8f);
        Assert.Equal(a.Branches.Count, b.Branches.Count);
        Assert.Equal(a.Leaves.Count, b.Leaves.Count);
        for (int i = 0; i < a.Branches.Count; i++) Assert.Equal(a.Branches[i].Points, b.Branches[i].Points);
        Assert.NotEqual(a.Height, TreeSkeleton.Grow(Get("oak"), 43, 0.8f).Height);
    }

    [Theory]
    [InlineData("oak")]
    [InlineData("birch")]
    [InlineData("spruce")]
    public void TreesGetTallerThickerAndBushierAsTheyGrow(string name)
    {
        var species = Get(name);
        TreeSkeleton? previous = null;
        foreach (float stage in new[] { 0f, 0.1f, 0.3f, 0.6f, 1f, 1.5f })
        {
            var tree = TreeSkeleton.Grow(species, 7, stage);
            Assert.NotEmpty(tree.Leaves);
            if (previous != null)
            {
                Assert.True(tree.Height > previous.Height, $"{name} {stage}: height");
                Assert.True(tree.Trunk.Radii[1] > previous.Trunk.Radii[1], $"{name} {stage}: trunk");
                Assert.True(tree.Branches.Count >= previous.Branches.Count, $"{name} {stage}: branches");
            }
            previous = tree;
        }
    }

    [Fact]
    public void SizesAreRealisticNextToThePlayer()
    {
        // The player is 1.8 blocks tall; a block is a metre.
        var sapling = TreeSkeleton.Grow(Get("oak"), 3, 0);
        var grown = TreeSkeleton.Grow(Get("oak"), 3, 1);
        Assert.InRange(sapling.Height, 0.2f, 0.8f);
        Assert.InRange(grown.Height, 12f, 22f);
        Assert.InRange(grown.Trunk.Radii[1] * 2, 0.5f, 1.3f);
        Assert.InRange(TreeSkeleton.Grow(Get("spruce"), 3, 1).Height, 16f, 28f);
    }

    [Fact]
    public void GrowingKeepsTheShapeOfExistingBranches()
    {
        // A branch keeps its key, side and angle from one stage to the next; only its size changes.
        var young = TreeSkeleton.Grow(Get("oak"), 11, 0.7f);
        var older = TreeSkeleton.Grow(Get("oak"), 11, 0.72f);
        var youngMains = young.Branches.Where(b => b.Level == 1).ToDictionary(b => b.Key);
        int compared = 0;
        foreach (var branch in older.Branches.Where(b => b.Level == 1))
        {
            if (!youngMains.TryGetValue(branch.Key, out var before)) continue;
            var a = Vector3.Normalize(before.Points[^1] - before.Points[0]);
            var b = Vector3.Normalize(branch.Points[^1] - branch.Points[0]);
            Assert.True(Vector3.Dot(a, b) > 0.95f);
            compared++;
        }
        Assert.True(compared > 3);
    }

    [Fact]
    public void CutBranchesStayCutAndTakeTheirSideBranchesAndLeaves()
    {
        var tree = TreeSkeleton.Grow(Get("oak"), 5, 1);
        int branch = tree.Branches.FindIndex(b => b.Level == 1 && b.LastDescendant > tree.Branches.IndexOf(b));
        var key = tree.Branches[branch].Key;
        var (volume, leaves, _) = tree.Subtree(branch);
        Assert.True(volume > 0 && leaves > 0);
        var cut = TreeSkeleton.Grow(Get("oak"), 5, 1.2f, new HashSet<uint> { key });
        Assert.DoesNotContain(cut.Branches, b => b.Key == key);
        Assert.True(cut.Leaves.Count < TreeSkeleton.Grow(Get("oak"), 5, 1.2f).Leaves.Count);
    }

    [Theory]
    [InlineData("oak")]
    [InlineData("birch")]
    [InlineData("spruce")]
    [InlineData("pine")]
    public void AimingAtTheTrunkWhereABranchGrowsOutHitsTheTrunk(string name)
    {
        // Branch roots sit inside the trunk and poke out of the bark; the trunk right behind wins the aim.
        int checkedRoots = 0;
        for (uint seed = 1; seed < 12; seed++)
        {
            var tree = TreeSkeleton.Grow(Get(name), seed, 1);
            foreach (var b in tree.Branches.Where(b => b.Level == 1 && b.Parent == 0))
            {
                var root = b.Points[0];
                var (axis, radius, _) = tree.Trunk.At(Math.Clamp(root.Y / tree.Trunk.Points[^1].Y, 0, 1));
                if (radius < 0.1f) continue;
                var side = new Vector3(b.Points[1].X - root.X, 0, b.Points[1].Z - root.Z);
                if (side.LengthSquared() < 1e-6f) continue;
                // Looking at the trunk across the branch: the branch leaves sideways, its root bulges out of the bark.
                var direction = Vector3.Normalize(new Vector3(-side.Z, 0, side.X));
                var origin = new Vector3(axis.X, root.Y, axis.Z) - direction * (radius + 1.5f);
                if (!tree.Raycast(origin, direction, 5, out float distance, out int hit)) continue;
                if (distance < 1.2f) continue; // Something else (a leaf, another branch) is clearly in front.
                Assert.Equal(0, hit);
                checkedRoots++;
            }
        }
        Assert.True(checkedRoots > 0);
    }

    [Fact]
    public void RaysHitTheTrunkAndMissNextToTheTree()
    {
        var tree = TreeSkeleton.Grow(Get("oak"), 5, 1);
        Assert.True(tree.Raycast(new Vector3(-3, 1, 0), Vector3.UnitX, 5, out float distance, out int branch));
        Assert.Equal(0, branch);
        Assert.InRange(distance, 2f, 3f);
        Assert.False(tree.Raycast(new Vector3(-3, 1, 4), Vector3.UnitX, 5, out _, out _));
    }

    [Fact]
    public void MeshDetailLevelsUseFewerTrianglesFurtherAway()
    {
        var tree = TreeSkeleton.Grow(Get("oak"), 5, 1);
        int previous = int.MaxValue;
        for (int detail = 0; detail < TreeMesher.DetailLevels; detail++)
        {
            int triangles = TreeMesher.TriangleCount(tree, detail);
            Assert.True(triangles > 0 && triangles < previous, $"detail {detail}: {triangles}");
            previous = triangles;
        }
        Assert.True(previous < 700);
    }

    [Fact]
    public void PlacementIsDeterministicAndFollowsBiomes()
    {
        var Species = NaturalTreeTests.Species.Where(s => s.Layer == TreeLayer.Tree).ToList();
        int forest = 0, plains = 0;
        for (int cx = 0; cx < 40; cx++)
        for (int cz = 0; cz < 40; cz++)
        {
            var a = TreePlacement.InCell(1, cx, cz, new BiomeChances((_, _) => Biome.Forest, Species));
            Assert.Equal(a, TreePlacement.InCell(1, cx, cz, new BiomeChances((_, _) => Biome.Forest, Species)));
            if (a is { } t)
            {
                forest++;
                Assert.InRange(t.X, cx * 8 + 1, cx * 8 + 6);
                Assert.InRange(t.Z, cz * 8 + 1, cz * 8 + 6);
            }
            if (TreePlacement.InCell(1, cx, cz, new BiomeChances((_, _) => Biome.Plains, Species)) != null) plains++;
            Assert.Null(TreePlacement.InCell(1, cx, cz, new BiomeChances((_, _) => Biome.Desert, Species)));
        }
        Assert.True(forest > 1600 * 0.6f, $"forest {forest}");
        Assert.True(plains < forest / 5, $"plains {plains}");
    }

    /// <summary>A flat world: grass at y 9, air above, everything loaded within x/z ±64.</summary>
    private sealed class FlatTerrain : IForestTerrain
    {
        public readonly Dictionary<(int, int, int), ushort> Edits = new();
        public ushort? BlockIfLoaded(int x, int y, int z)
        {
            if (Math.Abs(x) > 64 || Math.Abs(z) > 64 || y < -32 || y > 120) return null;
            if (Edits.TryGetValue((x, y, z), out ushort edit)) return edit;
            return y < 9 ? (ushort)1 : y == 9 ? (ushort)2 : (ushort)0;
        }
        public bool IsSoil(ushort block) => block == 2;
        public bool IsSolid(ushort block) => block is 1 or 2;
        public bool IsFluid(ushort block) => block == 3;
    }

    private static Forest FlatForest(IReadOnlyList<TreeSpecies> species, Biome biome, FlatTerrain terrain) =>
        new(species, (_, _) => biome, terrain, tile => FlatPlants(species, biome, tile));

    /// <summary>What the generator would find on <see cref="FlatTerrain"/>.</summary>
    private static List<GeneratedPlant> FlatPlants(IReadOnlyList<TreeSpecies> species, Biome biome, VegetationTile tile)
    {
        var plants = new List<GeneratedPlant>();
        if (tile.Y != 0) return plants;
        var trees = species.Where(s => s.Layer == TreeLayer.Tree).ToList();
        var shrubs = species.Where(s => s.Layer == TreeLayer.Shrub).ToList();
        for (int x = -16; x < 16; x++)
        for (int z = -16; z < 16; z++)
        {
            if (x is >= -8 and < 8 && z is >= -8 and < 8) Add(TreePlacement.InCell(1, x, z, new BiomeChances((_, _) => biome, trees)));
            Add(TreePlacement.ShrubInCell(1, x, z, new BiomeChances((_, _) => biome, shrubs), new BiomeChances((_, _) => biome, trees)));
        }
        return plants;

        void Add(TreeCandidate? candidate)
        {
            if (candidate is { } c && VegetationTile.Of(c.X, 9, c.Z) == tile)
                plants.Add(new GeneratedPlant(c.X, 10, c.Z, c.Species, c.Seed, c.Maturity));
        }
    }

    [Fact]
    public void ForestPlacesTreesOnTheGroundGrowsThemAndFellsThem()
    {
        var terrain = new FlatTerrain();
        var forest = FlatForest(Species, Biome.Forest, terrain);
        forest.Update(new Vector3(0, 20, 0), 40, 64, 0.01f);
        Assert.True(forest.TreeCount > 20);
        Assert.Contains(forest.Nearby(0, 10, 0, 40), t => t.Species.Layer == TreeLayer.Shrub);
        var tree = forest.Nearby(0, 10, 0, 40).First();
        Assert.Equal(10, tree.Y);

        // Growth: a sapling planted on grass grows over its species' time.
        Assert.True(forest.Plant(30, 10, 30, 1) || forest.Plant(31, 10, 33, 2));
        var sapling = forest.Nearby(30, 10, 30, 3).First(t => t.Maturity == 0);
        forest.GrowthRate = 1000;
        forest.Update(new Vector3(0, 20, 0), 40, 64, 1);
        Assert.True(sapling.Maturity > 0.3f);

        // Felling: a ray at the trunk removes the whole tree.
        var hit = forest.Raycast(tree.Base + new Vector3(-2.5f, 1.2f, 0), Vector3.UnitX, 5);
        Assert.NotNull(hit);
        int before = forest.TreeCount;
        var cut = forest.Cut(hit!.Value);
        Assert.True(cut.Felled || forest.TreeCount == before);
        if (cut.Felled) Assert.Equal(before - 1, forest.TreeCount);

        // Taking the ground away fells a tree as well.
        var other = forest.Nearby(0, 10, 0, 40).First();
        terrain.Edits[(other.X, other.Y - 1, other.Z)] = 0;
        int count = forest.TreeCount;
        forest.Update(new Vector3(0, 20, 0), 40, 64, 1.1f);
        Assert.Equal(count - 1, forest.TreeCount);
    }

    [Fact]
    public void ThickTrunksBlockMovementNearThePlayer()
    {
        var forest = FlatForest(Species, Biome.Forest, new FlatTerrain());
        forest.Update(new Vector3(0, 20, 0), 40, 64, 0.01f);
        var grown = forest.Nearby(0, 10, 0, 20).FirstOrDefault(t => t.Maturity >= 1);
        Assert.NotNull(grown);
        Assert.True(forest.IsTrunkCell(grown!.X, grown.Y, grown.Z));
        Assert.False(forest.IsTrunkCell(grown.X, grown.Y + 40, grown.Z));
    }

    [Fact]
    public void SavedForestComesBackWithCutsAndFelledTreesGone()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ec-forest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var forest = FlatForest(Species, Biome.Forest, new FlatTerrain());
            forest.Update(new Vector3(0, 20, 0), 40, 64, 0.01f);
            var felled = forest.Nearby(0, 10, 0, 40).First();
            var trimmed = forest.Nearby(0, 10, 0, 40).First(t => t != felled && t.Skeleton.Branches.Count > 2);
            forest.Cut(new TreeHit(felled, 0, 1));
            forest.Cut(new TreeHit(trimmed, 1, 1));
            int count = forest.TreeCount;
            ForestStore.Save(forest, dir);

            var loaded = FlatForest(Species, Biome.Forest, new FlatTerrain());
            Assert.True(ForestStore.TryLoad(loaded, dir));
            loaded.Update(new Vector3(0, 20, 0), 40, 64, 0.01f);
            Assert.Equal(count, loaded.TreeCount);
            Assert.DoesNotContain(loaded.Nearby(0, 10, 0, 40), t => t.X == felled.X && t.Z == felled.Z);
            var back = loaded.Nearby(0, 10, 0, 40).Single(t => t.X == trimmed.X && t.Z == trimmed.Z);
            Assert.Equal(trimmed.Removed, back.Removed);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void RemoteCutsAndPlantsApplyOnceAndWaitForTreesNotPlacedYet()
    {
        var terrain = new FlatTerrain();
        var forest = FlatForest(Species, Biome.Forest, terrain);
        forest.Update(new Vector3(0, 20, 0), 40, 64, 0.01f);
        var tree = forest.Nearby(0, 10, 0, 40).First(t => t.Skeleton.Branches.Count > 3);
        uint branch = tree.Skeleton.Branches[2].Key;
        Assert.Null(forest.ApplyCut(tree.X, tree.Y, tree.Z, branch));
        Assert.Contains(branch, tree.Removed);
        Assert.Null(forest.ApplyCut(tree.X, tree.Y, tree.Z, branch)); // Twice: no change.
        int count = forest.TreeCount;
        Assert.Same(tree, forest.ApplyCut(tree.X, tree.Y, tree.Z, 0));
        Assert.Equal(count - 1, forest.TreeCount);

        // A tree outside the placed area gets its cut when it is placed: a felled one never appears.
        var other = FlatForest(Species, Biome.Forest, terrain);
        var far = forest.Nearby(0, 10, 0, 40).OrderByDescending(t => Math.Abs(t.X) + Math.Abs(t.Z)).First();
        other.ApplyCut(far.X, far.Y, far.Z, 0);
        other.Update(new Vector3(0, 20, 0), 40, 64, 0.01f);
        Assert.DoesNotContain(other.Nearby(far.X, 10, far.Z, 0), t => t.X == far.X && t.Z == far.Z);

        // A planted sapling appears once, also when the ground loads later.
        var free = (X: 50, Z: 50);
        while (forest.Nearby(free.X, 10, free.Z, 2).Any()) free.X++;
        forest.ApplyPlant(free.X, 10, free.Z, 7);
        forest.ApplyPlant(free.X, 10, free.Z, 7);
        Assert.Single(forest.Nearby(free.X, 10, free.Z, 0));
        forest.ApplyPlant(100, 10, 0, 7); // Not loaded: waits.
        Assert.Empty(forest.Nearby(100, 10, 0, 0));
    }

    [Fact]
    public void TheTrunkAloneMatchesTheFullTreeAndRoughBoundsHoldTheTree()
    {
        foreach (var species in Species)
        foreach (float maturity in new[] { 0.05f, 0.5f, 1f, 1.6f })
        {
            var full = TreeSkeleton.Grow(species, 99, maturity);
            var trunk = TreeSkeleton.GrowTrunk(species, 99, maturity);
            Assert.Equal(full.Trunk.Points, trunk.Trunk.Points);
            Assert.Single(trunk.Branches);

            var forest = FlatForest([species], Biome.Forest, new FlatTerrain());
            Assert.True(forest.Plant(0, 10, 0, 3, maturity));
            var tree = forest.Nearby(0, 10, 0, 0).Single();
            var (height, reach) = tree.RoughBounds();
            foreach (var leaf in tree.Skeleton.Leaves)
            {
                Assert.InRange(leaf.Center.Y, -1, height);
                Assert.True(new Vector2(leaf.Center.X, leaf.Center.Z).Length() + leaf.Size * 0.5f <= reach, $"{species.Name} {maturity}");
            }
        }
    }

    [Fact]
    public void ShrubsFillTheirOwnGridAwayFromTrees()
    {
        var trees = Species.Where(s => s.Layer == TreeLayer.Tree).ToList();
        var shrubs = Species.Where(s => s.Layer == TreeLayer.Shrub).ToList();
        int count = 0;
        for (int cx = 0; cx < 60; cx++)
        for (int cz = 0; cz < 60; cz++)
        {
            if (TreePlacement.ShrubInCell(1, cx, cz, new BiomeChances((_, _) => Biome.Forest, shrubs), new BiomeChances((_, _) => Biome.Forest, trees)) is not { } shrub) continue;
            count++;
            Assert.Equal(TreeLayer.Shrub, shrub.Species.Layer);
            Assert.InRange(shrub.X, cx * 4, cx * 4 + 3);
            for (int tx = shrub.X / 8 - 1; tx <= shrub.X / 8 + 1; tx++)
            for (int tz = shrub.Z / 8 - 1; tz <= shrub.Z / 8 + 1; tz++)
                if (TreePlacement.InCell(1, tx, tz, new BiomeChances((_, _) => Biome.Forest, trees)) is { } tree)
                    Assert.True(new Vector2(tree.X - shrub.X, tree.Z - shrub.Z).Length() >= TreePlacement.ShrubClearance);
        }
        Assert.InRange(count, 60 * 60 * 0.05, 60 * 60 * 0.2);
        Assert.Null(TreePlacement.ShrubInCell(1, 3, 3, new BiomeChances((_, _) => Biome.Desert, shrubs), new BiomeChances((_, _) => Biome.Desert, trees)));
        // Saplings always grow into trees.
        for (uint roll = 0; roll < 200; roll++)
        {
            var forest = FlatForest(Species, Biome.Forest, new FlatTerrain());
            Assert.True(forest.Plant(0, 10, 0, roll * 7919));
            Assert.Equal(TreeLayer.Tree, forest.Nearby(0, 10, 0, 0).Single().Species.Layer);
        }
    }

    [Fact]
    public void ATreeStopsGrowingUnderARoof()
    {
        var terrain = new FlatTerrain();
        var forest = FlatForest(Species.Where(s => s.Name == "oak").ToList(), Biome.Meadow, terrain);
        Assert.True(forest.Plant(0, 10, 0, 1, 0.3f));
        var tree = forest.Nearby(0, 10, 0, 0).Single();
        for (int y = 11; y < 40; y++) terrain.Edits[(0, y, 0)] = 0;
        terrain.Edits[(0, 10 + (int)tree.Skeleton.Height + 1, 0)] = 1; // A roof just above the tip.
        forest.Update(Vector3.Zero, 20, 64, 1.1f);
        Assert.True(tree.Stunted);
        float before = tree.Maturity;
        forest.Update(Vector3.Zero, 20, 64, 600);
        Assert.Equal(before, tree.Maturity);
        terrain.Edits.Clear();
        forest.Update(Vector3.Zero, 20, 64, 1.1f);
        Assert.False(tree.Stunted);
        forest.Update(Vector3.Zero, 20, 64, 600);
        Assert.True(tree.Maturity > before);
    }

    /// <summary>The end of the trunk is kept without the trunk; it has to follow the growth.</summary>
    [Fact]
    public void TheTipFollowsTheGrowth()
    {
        var tree = new Tree(1, 5, 6, 7, TreeSpecies.LoadAll()[0], 1234, 0.2f);
        foreach (float maturity in (float[])[0.2f, 0.5f, 1, 1.4f])
        {
            tree.Maturity = maturity;
            Assert.Equal(tree.Trunk.Points[^1], tree.Tip);
            Assert.Equal(tree.Skeleton.Trunk.Points[^1], tree.Tip);
        }
    }
}
