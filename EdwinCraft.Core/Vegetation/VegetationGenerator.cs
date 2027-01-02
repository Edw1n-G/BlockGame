using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// A cube of <see cref="Size"/>³ blocks whose vegetation is decided together. A plant belongs to the tile that holds the
/// block it stands on. X and Z are canonical on a wrap-around world.
/// </summary>
public readonly record struct VegetationTile(int X, int Y, int Z)
{
    public const int Size = 256;

    /// <summary>The tile of a ground block.</summary>
    public static VegetationTile Of(int x, int groundY, int z) =>
        new(Math.DivRem(WorldWrap.Block(x), Size, out int rx) - (rx < 0 ? 1 : 0),
            Math.DivRem(groundY, Size, out int ry) - (ry < 0 ? 1 : 0),
            Math.DivRem(WorldWrap.Block(z), Size, out int rz) - (rz < 0 ? 1 : 0));
}

/// <summary>A tree or shrub of the untouched world: the trunk base stands in cell (X, Y, Z), on the ground block below.</summary>
public readonly record struct GeneratedPlant(int X, int Y, int Z, TreeSpecies Species, uint Seed, float Maturity);

/// <summary>
/// The vegetation the world starts with. A pure function of the world seed and the terrain density, evaluated without
/// any chunk: the trees around the player (<see cref="Forest"/>) and the ones on far terrain levels come from the same
/// call, so a tree stands at the same block at every distance. The candidates come from <see cref="TreePlacement"/>;
/// each stands on every piece of open ground in its column (the terrain has floating islands at all heights) that has
/// <see cref="Headroom"/> air blocks above. Thread safe.
/// </summary>
public sealed class VegetationGenerator
{
    /// <summary>Air blocks above the ground a plant needs, so caves and narrow ledges stay bare.</summary>
    public const int Headroom = 20;
    /// <summary>Blocks a tree keeps from the walls of a house.</summary>
    internal const int TreeDistance = 3;
    private const int Size = VegetationTile.Size;
    // Coarse density grid that finds the parts of a tile that can hold a surface.
    private const int Coarse = 16, CoarseCells = Size / Coarse, CoarsePoints = CoarseCells + 1;
    // Between two samples this far apart the ground is found by halving, so thinner layers of rock or air go unnoticed.
    private const int Step = 8, StepsPerCell = Coarse / Step;

    private readonly TerrainGenerator _terrain;
    private readonly PlantChances _trees, _shrubs;
    private readonly int _seed;
    // One per worker: a tile asks for the density at some 100,000 places.
    private readonly ThreadLocal<Samples> _samples;

    public VegetationGenerator(TerrainGenerator terrain, IReadOnlyList<TreeSpecies> species)
    {
        _terrain = terrain;
        _seed = terrain.Settings.Seed;
        _samples = new(() => new(terrain));
        (_trees, _shrubs) = (Chances(TreeLayer.Tree), Chances(TreeLayer.Shrub));

        PlantChances Chances(TreeLayer layer)
        {
            var kinds = species.Where(s => s.Layer == layer).ToArray();
            return terrain.Biomes.Climate is { } climate ? new PlanetFlora(climate.Atlas, kinds)
                : new BiomeChances((x, z) => Biomes.MixAt(terrain.Settings, x, z), kinds);
        }
    }

    /// <summary>Every plant of a tile, in a fixed order.</summary>
    public List<GeneratedPlant> Generate(VegetationTile tile)
    {
        var plants = new List<GeneratedPlant>();
        int x0 = tile.X * Size, y0 = tile.Y * Size, z0 = tile.Z * Size;
        int lowest = _terrain.LowestPlantY;
        if (y0 + Size <= lowest) return plants;

        // Most tiles are all rock or all sky. The same test ends the search in the far terrain's octree.
        const int rough = 5;
        Span<float> roughField = stackalloc float[rough * rough * rough];
        _terrain.FillDensity(roughField, x0, y0, z0, Size / (rough - 1), rough, rough, rough);
        if (_terrain.IsUniform(roughField, rough, rough, rough, y0, Size / (rough - 1))) return plants;

        var field = new float[CoarsePoints * CoarsePoints * CoarsePoints];
        _terrain.FillDensity(field, x0, y0, z0, Coarse, CoarsePoints, CoarsePoints, CoarsePoints);
        // Per column of coarse cells: a bit for each cell the surface may pass through.
        var open = new uint[CoarseCells * CoarseCells];
        bool any = false;
        for (int cz = 0; cz < CoarseCells; cz++)
        for (int cx = 0; cx < CoarseCells; cx++)
        for (int cy = 0; cy < CoarseCells; cy++)
            if (y0 + (cy + 1) * Coarse > lowest && MayHoldSurface(field, cx, cy, cz))
            {
                open[cz * CoarseCells + cx] |= 1u << cy;
                any = true;
            }
        if (!any) return plants;

        var candidates = new List<TreeCandidate>();
        CollectCandidates(x0, z0, open, candidates);
        FindGround(candidates, open, x0, y0, z0, lowest, plants);
        return plants;
    }

    // The field can cross zero in the cell when its corners differ in sign or come close compared to how much they vary.
    private static bool MayHoldSurface(float[] field, int cx, int cy, int cz)
    {
        float min = float.MaxValue, max = float.MinValue;
        for (int c = 0; c < 8; c++)
        {
            float d = field[cx + (c & 1) + ((cy + (c >> 1 & 1)) + (cz + (c >> 2)) * CoarsePoints) * CoarsePoints];
            min = MathF.Min(min, d);
            max = MathF.Max(max, d);
        }
        float margin = (max - min) * 0.25f;
        return min - margin < 0 && max + margin >= 0;
    }

    private void CollectCandidates(int x0, int z0, uint[] open, List<TreeCandidate> candidates)
    {
        const int treeCells = Size / TreePlacement.CellSize, shrubCells = Size / TreePlacement.ShrubCellSize;
        for (int cz = 0; cz < treeCells; cz++)
        for (int cx = 0; cx < treeCells; cx++)
            if (open[cz * CoarseCells / treeCells * CoarseCells + cx * CoarseCells / treeCells] != 0
                && TreePlacement.InCell(_seed, x0 / TreePlacement.CellSize + cx, z0 / TreePlacement.CellSize + cz, _trees) is { } tree
                && _terrain.IsOnMap(tree.X, tree.Z))
                candidates.Add(tree);
        for (int cz = 0; cz < shrubCells; cz++)
        for (int cx = 0; cx < shrubCells; cx++)
            if (open[cz * CoarseCells / shrubCells * CoarseCells + cx * CoarseCells / shrubCells] != 0
                && TreePlacement.ShrubInCell(_seed, x0 / TreePlacement.ShrubCellSize + cx, z0 / TreePlacement.ShrubCellSize + cz, _shrubs, _trees) is { } shrub
                && _terrain.IsOnMap(shrub.X, shrub.Z))
                candidates.Add(shrub);
    }

    // Finds the ground blocks under the candidates. All density samples of a pass go to the noise in one batch.
    private void FindGround(List<TreeCandidate> candidates, uint[] open, int x0, int y0, int z0, int lowest, List<GeneratedPlant> plants)
    {
        var samples = _samples.Value!;
        samples.Clear();
        for (int i = 0; i < candidates.Count; i++)
            foreach (int cell in OpenCells(open, candidates[i], x0, z0))
                for (int s = 0; s <= StepsPerCell; s++) samples.Add(candidates[i], y0 + cell * Coarse + s * Step);
        samples.Run();

        // Solid below, air above: the ground lies in between.
        var found = new List<(int Candidate, int Solid)>();
        for (int i = 0, n = 0; i < candidates.Count; i++)
            foreach (int cell in OpenCells(open, candidates[i], x0, z0))
            {
                for (int s = 0; s < StepsPerCell; s++)
                    if (samples.Solid(n + s) && !samples.Solid(n + s + 1)) found.Add((i, y0 + cell * Coarse + s * Step));
                n += StepsPerCell + 1;
            }

        for (int half = Step / 2; half > 0; half /= 2)
        {
            samples.Clear();
            foreach (var (i, solid) in found) samples.Add(candidates[i], solid + half);
            samples.Run();
            for (int k = 0; k < found.Count; k++)
                if (samples.Solid(k)) found[k] = (found[k].Candidate, found[k].Solid + half);
        }

        found.RemoveAll(f => f.Solid < lowest || _terrain.IsShore(candidates[f.Candidate].X, f.Solid, candidates[f.Candidate].Z)
            || f.Solid < _terrain.WaterAt(candidates[f.Candidate].X, candidates[f.Candidate].Z)
            || _terrain.IsCliff(candidates[f.Candidate].X, candidates[f.Candidate].Z));
        samples.Clear();
        // The first blocks one by one, for low overhangs, then every fourth.
        const int near = 2, checks = near + Headroom / 4;
        foreach (var (i, solid) in found)
            for (int c = 1; c <= checks; c++) samples.Add(candidates[i], solid + 1 + (c <= near ? c : (c - near) * 4));
        samples.Run();
        for (int k = 0; k < found.Count; k++)
        {
            bool clear = true;
            for (int c = 0; c < checks && clear; c++) clear = !samples.Solid(k * checks + c);
            if (!clear) continue;
            var (i, solid) = found[k];
            var t = candidates[i];
            if (_terrain.Structures?.Blocks(t.X, solid + 1, t.Z, t.Species.Layer == TreeLayer.Tree ? TreeDistance : 1) == true) continue;
            if (_terrain.Caverns?.Blocks(t.X, solid + 1, t.Z, 1) == true) continue;
            // The islands above one another in a column would otherwise all grow the same tree.
            plants.Add(new GeneratedPlant(t.X, solid + 1, t.Z, t.Species, t.Seed ^ (uint)solid * 2654435761u, t.Maturity));
        }
    }

    private static BitRange OpenCells(uint[] open, in TreeCandidate c, int x0, int z0) =>
        new(open[(c.Z - z0) / Coarse * CoarseCells + (c.X - x0) / Coarse]);

    /// <summary>Enumerates the set bits of a mask.</summary>
    private struct BitRange(uint bits)
    {
        private uint _bits = bits;
        public int Current { get; private set; }
        public readonly BitRange GetEnumerator() => this;
        public bool MoveNext()
        {
            if (_bits == 0) return false;
            Current = System.Numerics.BitOperations.TrailingZeroCount(_bits);
            _bits &= _bits - 1;
            return true;
        }
    }

    /// <summary>Asks whether there is rock at many places, a part at a time, and keeps only the answers.</summary>
    private sealed class Samples(TerrainGenerator terrain)
    {
        private const int Part = 1024;
        private readonly float[] _x = new float[Part], _y = new float[Part], _z = new float[Part], _density = new float[Part];
        private readonly List<bool> _solid = [];
        private int _waiting;

        public void Clear() { _solid.Clear(); _waiting = 0; }
        public void Add(in TreeCandidate c, int y)
        {
            if (_waiting == Part) Run();
            (_x[_waiting], _y[_waiting], _z[_waiting]) = (c.X, y, c.Z);
            _waiting++;
        }
        public bool Solid(int i) => _solid[i];

        /// <summary>Answers what is still open. Call it after the last <see cref="Add"/>.</summary>
        public void Run()
        {
            terrain.SampleDensity(_density.AsSpan(0, _waiting), _x.AsSpan(0, _waiting), _y.AsSpan(0, _waiting), _z.AsSpan(0, _waiting));
            for (int i = 0; i < _waiting; i++) _solid.Add(TerrainGenerator.IsSolid(_density[i]));
            _waiting = 0;
        }
    }
}
