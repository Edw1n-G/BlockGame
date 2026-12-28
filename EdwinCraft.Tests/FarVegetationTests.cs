using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Core.Vegetation;
using Xunit;

namespace EdwinCraft.Tests;

/// <summary>Plants stand at the same block on every LOD level, and that block is real ground.</summary>
public class FarVegetationTests
{
    private static readonly IReadOnlyList<TreeSpecies> Species = TreeSpecies.LoadAll();
    private static readonly PlantSprites Sprites = new(Species);

    private static (TerrainGenerator Terrain, BlockRegistry Registry) NewTerrain()
    {
        var settings = new GameSettings { Seed = 1 };
        var registry = new BlockRegistry();
        registry.InitializeHeadless();
        return (new TerrainGenerator(new NoiseCalculator(settings), settings, registry), registry);
    }

    private static VegetationTile[] SomeTiles => [new(0, 0, 0), new(-4, 0, 3), new(7, 0, -9), new(2, 3, 5), new(-6, 2, -1)];

    [Fact]
    public void GeneratedPlantsStandOnTheSoilOfTheRealChunks()
    {
        var (terrain, registry) = NewTerrain();
        var generator = new VegetationGenerator(terrain, Species);
        ushort grass = registry.RequireRoleBlock(BlockRoles.Grass), snow = registry.RequireRoleBlock(BlockRoles.Snow), sand = registry.RequireRoleBlock(BlockRoles.Sand);
        var soils = new HashSet<ushort> { grass, snow };
        foreach (var surface in BiomeSurface.Resolve(BiomeSurfaceDefinition.Shipped, registry)) if (surface is not null) soils.UnionWith([surface.Top, surface.Patch]);
        int trees = 0, shrubs = 0;
        foreach (var tile in SomeTiles)
        foreach (var plant in generator.Generate(tile).Where((_, i) => i % 23 == 0))
        {
            Assert.Equal(tile, VegetationTile.Of(plant.X, plant.Y - 1, plant.Z));
            ushort ground = BlockAt(terrain, plant.X, plant.Y - 1, plant.Z);
            if (ground == sand) Assert.Equal(Biome.Desert, Biomes.GroundAt(terrain.Settings, plant.X, plant.Z));
            else Assert.Contains(ground, soils);
            for (int up = 0; up < 3; up++) Assert.Equal(0, BlockAt(terrain, plant.X, plant.Y + up, plant.Z));
            if (plant.Species.Layer == TreeLayer.Tree) trees++; else shrubs++;
        }
        Assert.True(trees > 20 && shrubs > 10, $"{trees} trees, {shrubs} shrubs");
    }

    private static ushort BlockAt(TerrainGenerator terrain, int x, int y, int z)
    {
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        return terrain.GenerateChunk(ChunkData.WorldToChunkCoord(x, y, z)).GetBlock(lx, ly, lz);
    }

    [Fact]
    public void DistantPlantsAreTheForestsTrees()
    {
        var (terrain, _) = NewTerrain();
        var generator = new VegetationGenerator(terrain, Species);
        var forest = new Forest(Species, (_, _) => Biome.Meadow, new Unloaded(), generator.Generate);
        forest.Update(new Vector3(128, 128, 128), 100, 100, 0);
        var tile = new VegetationTile(0, 0, 0);
        Assert.True(forest.IsPlanted(tile));
        var near = forest.TreesIn(tile).Select(t => (t.X, t.Y, t.Z, t.Species, t.Seed)).ToHashSet();
        Assert.True(near.Count > 50);
        var generated = generator.Generate(tile);
        Assert.Equal(near, generated.Select(p => (p.X, p.Y, p.Z, p.Species, p.Seed)).ToHashSet());

        // Packed for the GPU, untouched and visited tiles say the same, and nothing is lost of the position.
        var far = FarPlant.Pack(tile, generated, Sprites);
        Assert.Equal(far.ToHashSet(), FarPlant.Pack(tile, forest.TreesIn(tile), Sprites).ToHashSet());
        Assert.Equal(near.Select(t => (t.X, t.Y, t.Z)).ToHashSet(), far.Select(p => p.Cell(tile)).ToHashSet());

        // A felled tree is gone in the distance too.
        var felled = forest.TreesIn(tile).First();
        forest.Cut(new TreeHit(felled, 0, 1));
        Assert.DoesNotContain((felled.X, felled.Y, felled.Z), FarPlant.Pack(tile, forest.TreesIn(tile), Sprites).Select(p => p.Cell(tile)));
    }

    private sealed class Unloaded : IForestTerrain
    {
        public ushort? BlockIfLoaded(int x, int y, int z) => null;
        public bool IsSoil(ushort block) => true;
        public bool IsSolid(ushort block) => block != 0;
        public bool IsFluid(ushort block) => false;
    }

    [Fact]
    public void PackingKeepsEveryCornerOfNegativeTiles()
    {
        var tile = new VegetationTile(-1, -2, 3);
        foreach (int x in new[] { -256, -1 })
        foreach (int ground in new[] { -512, -257 })
        foreach (int z in new[] { 768, 1023 })
        {
            Assert.Equal(tile, VegetationTile.Of(x, ground, z));
            var packed = FarPlant.Pack(tile, x, ground + 1, z, 201, 23.5f);
            Assert.Equal((x, ground + 1, z), packed.Cell(tile));
            Assert.Equal(201, packed.Sprite);
            Assert.Equal(23.5f, packed.Height, 2);
        }
    }

    [Fact]
    public void PicturesFollowSpeciesAndGrowth()
    {
        var oak = Species.First(s => s.Name == "oak");
        int young = Sprites.For(oak, 5, 0.1f), grown = Sprites.For(oak, 5, 1f);
        Assert.NotEqual(young, grown);
        Assert.Same(oak, Sprites.Skeleton(grown).Species);
        Assert.Equal(1f, Sprites.Skeleton(grown).Maturity);
        foreach (var s in Species)
        foreach (float maturity in new[] { 0.05f, 0.5f, 1.2f, 1.6f })
            Assert.InRange(Sprites.For(s, 99, maturity), 0, Sprites.Count - 1);
        Assert.Equal(TreeSkeleton.Grow(oak, 5, 0.7f).Height, TreeSkeleton.HeightOf(oak, 5, 0.7f));
    }

    [Fact]
    public void TheSelectionCoversLod4NearestFirst()
    {
        var settings = new GameSettings();
        float radius = FarPlantSelection.Radius(settings);
        Assert.True(radius >= new Core.Terrain.Lod.LodTree(settings).RefineDistances[5]);
        var tiles = FarPlantSelection.Around(new Vector3(100, 80, -30), 1000);
        Assert.Equal(new VegetationTile(0, 0, -1), tiles[0]);
        Assert.Equal(tiles.Count, tiles.Distinct().Count());
        Assert.Contains(VegetationTile.Of(1090, 80, -30), tiles);
        Assert.DoesNotContain(VegetationTile.Of(1300, 80, -30), tiles);
    }

    [Fact]
    public void ForestsSavedBeforeTilesKeepTheirTreesAndGaps()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ec-forest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var oak = Species.First(s => s.Name == "oak");
            // Version 1: one column with all cells decided, holding a single tree at (3, 10, 3).
            using (var w = new BinaryWriter(File.Create(Path.Combine(dir, ForestStore.FileName))))
            {
                w.Write(0x52544345); w.Write(1); w.Write(1); w.Write("oak"); w.Write(1);
                w.Write(0); w.Write(0); w.Write((1 << 20) - 1); w.Write(1);
                w.Write(3); w.Write(10); w.Write(3); w.Write((ushort)0); w.Write(77u); w.Write(0.8f); w.Write((ushort)0);
            }
            GeneratedPlant[] plants =
            [
                new(3, 10, 3, oak, 1, 1),   // The saved tree itself.
                new(3, 90, 3, oak, 1, 1),   // The same cell on an island above: new.
                new(11, 10, 3, oak, 1, 1),  // Felled before the save.
                new(20, 10, 3, oak, 1, 1),  // Another column: new.
            ];
            var forest = new Forest(Species, (_, _) => Biome.Meadow, new Unloaded(), t => plants.Where(p => VegetationTile.Of(p.X, p.Y - 1, p.Z) == t).ToList());
            Assert.True(ForestStore.TryLoad(forest, dir));
            forest.Update(Vector3.Zero, 50, 100, 0);
            Assert.Equal([(3, 10), (3, 90), (20, 10)], forest.TreesIn(new(0, 0, 0)).Select(t => (t.X, t.Y)).Order());
            Assert.Equal(77u, forest.Nearby(3, 10, 3, 0).Single().Seed);

            ForestStore.Save(forest, dir);
            var again = new Forest(Species, (_, _) => Biome.Meadow, new Unloaded(), _ => plants);
            Assert.True(ForestStore.TryLoad(again, dir));
            again.Update(Vector3.Zero, 50, 100, 0);
            Assert.Equal(3, again.TreesIn(new(0, 0, 0)).Count());
        }
        finally { Directory.Delete(dir, true); }
    }
}
