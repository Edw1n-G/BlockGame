using System.Buffers;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Planet;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// What grows where on a planet: every species by what it likes (<see cref="Habitat"/>), more of all beside water, and each
/// species common in some regions and rare in others. Worked out per point of the map when someone first asks. Thread safe.
/// </summary>
public sealed class PlanetFlora : PlantChances
{
    /// <summary>Plants never stand denser than this chance per cell, or trees would grow into each other.</summary>
    private const float MostTogether = 0.7f;
    /// <summary>So many more plants stand right beside a river or lake than the same ground has elsewhere.</summary>
    public const float MoreAtWater = 0.6f;
    /// <summary>Regions in which a species is common: how often they change around the planet, how strongly, and between which powers of two.</summary>
    private const int RegionCells = 14;
    private const float RegionStrength = 5, Rarest = -2, Commonest = 2.4f;
    /// <summary>Clearings and open land between the woods, the same for all species: how often around the planet, how strongly, and down to which power of two.</summary>
    private const int ClearingCells = 36;
    private const float ClearingStrength = 9, Openest = -4;
    /// <summary>A species gives a place its name when it is this part of the trees there, and these are at least so dense.</summary>
    private const float LeadingPart = 0.4f, LeadingTrees = 0.08f;

    private const float IslandWarmth = 7, IslandMoisture = 1.1f;

    private const int TileBits = 4, TileSize = 1 << TileBits, NoLand = 255;

    private sealed class Tile
    {
        /// <summary>The species that grow anywhere in the tile, few of them all, and the chance of each at every point.</summary>
        public int[] Species = [];
        public float[] Chances = [];
        public readonly float[] Total = new float[TileSize * TileSize];
        public readonly byte[] Land = new byte[TileSize * TileSize];
    }

    private readonly PlanetAtlas _atlas;
    private readonly bool _sumsOnly;
    private readonly int[] _salts;
    private readonly Tile?[] _tiles;
    private readonly int _tilesAcross;

    /// <param name="sumsOnly">Keeps only what all species make together, for callers that never ask <see cref="At"/>.</param>
    public PlanetFlora(PlanetAtlas atlas, IReadOnlyList<TreeSpecies> species, bool sumsOnly = false) : base(species)
    {
        _atlas = atlas;
        _sumsOnly = sumsOnly;
        // By name, so a new species does not move the others.
        _salts = [.. species.Select(s => s.Name.Aggregate(17, (hash, letter) => unchecked(hash * 31 + letter)) & 0xFFFFFF)];
        _tilesAcross = (atlas.Grid.Size + TileSize - 1) >> TileBits;
        _tiles = new Tile?[_tilesAcross * _tilesAcross];
    }

    public override float Most => MostTogether;

    /// <summary>The chance of any of the species at a point of the map.</summary>
    public float TotalAt(int point) => TileOf(point, out int i).Total[i];

    /// <summary>The biome that the most common tree of a point makes of it; null where none does.</summary>
    public Biome? LandAt(int point) => TileOf(point, out int i).Land[i] is var land and not NoLand ? (Biome)land : null;

    public override void At(int x, int z, Span<float> chances)
    {
        if (_sumsOnly) throw new InvalidOperationException("Made for sums only.");
        chances.Clear();
        var grid = _atlas.Grid;
        float column = (x + grid.Period / 2f) / grid.Spacing - 0.5f, row = (z + grid.Period / 2f) / grid.Spacing - 0.5f;
        int left = (int)MathF.Floor(column), top = (int)MathF.Floor(row);
        float right = column - left, down = row - top;
        for (int corner = 0; corner < 4; corner++)
        {
            float share = ((corner & 1) == 0 ? 1 - right : right) * (corner < 2 ? 1 - down : down);
            if (share <= 0) continue;
            var tile = TileOf(grid.At(left + (corner & 1), top + (corner >> 1)), out int point);
            if (tile.Total[point] <= 0) continue;
            int[] species = tile.Species;
            var there = tile.Chances.AsSpan(point * species.Length, species.Length);
            for (int i = 0; i < species.Length; i++) chances[species[i]] += share * there[i];
        }
    }

    private Tile TileOf(int point, out int within)
    {
        int column = _atlas.Grid.Column(point), row = _atlas.Grid.Row(point);
        within = (row & TileSize - 1) << TileBits | column & TileSize - 1;
        ref var slot = ref _tiles[(row >> TileBits) * _tilesAcross + (column >> TileBits)];
        // Two threads may make the same one; they get the same numbers.
        if (Volatile.Read(ref slot) is { } known) return known;
        var tile = new Tile();
        int count = Species.Count;
        var all = ArrayPool<float>.Shared.Rent(TileSize * TileSize * count);
        all.AsSpan(0, TileSize * TileSize * count).Clear();
        for (int z = 0, i = 0; z < TileSize; z++)
        for (int x = 0; x < TileSize; x++, i++)
        {
            int at = _atlas.Grid.At((column & -TileSize) + x, (row & -TileSize) + z);
            Grow(at, all.AsSpan(i * count, count), out tile.Total[i], out tile.Land[i]);
        }
        if (!_sumsOnly) Keep(tile, all, count);
        ArrayPool<float>.Shared.Return(all);
        Volatile.Write(ref slot, tile);
        return tile;
    }

    private static void Keep(Tile tile, float[] all, int count)
    {
        const int points = TileSize * TileSize;
        var species = new List<int>();
        for (int s = 0; s < count; s++)
            for (int i = 0; i < points; i++)
                if (all[i * count + s] != 0) { species.Add(s); break; }
        tile.Species = [.. species];
        tile.Chances = new float[points * species.Count];
        for (int i = 0, at = 0; i < points; i++)
            foreach (int s in tile.Species) tile.Chances[at++] = all[i * count + s];
    }

    private void Grow(int point, Span<float> chances, out float total, out byte land)
    {
        (total, land) = (0, NoLand);
        if (_atlas.IsSea(point) && _atlas.HeightAt(point) < -4) return;
        var grid = _atlas.Grid;
        float u = grid.Column(point) / (float)grid.Size, v = grid.Row(point) / (float)grid.Size;
        var place = new LocalValues(_atlas.TemperatureAt(point), _atlas.MoistureAt(point), _atlas.SlopeAt(point), _atlas.MagicAt(point), 0);
        var (blockX, blockZ) = grid.Block(point);
        place = place with { Gloom = _atlas.Relief.GloomAt(blockX, blockZ) };
        // The land of a floating island is level, and its crystals keep it warm and moist.
        if (_atlas.Islands.Covers(blockX, blockZ))
            place = place with { Slope = 0, Temperature = place.Temperature + IslandWarmth, Moisture = MathF.Max(place.Moisture, IslandMoisture) };
        float dense = 1 + MoreAtWater * Math.Clamp((place.Moisture - _atlas.RainAt(point)) / GroundWater.AtTheBank, 0, 1);
        // Water leaves fewer clearings, too.
        float clearing = MathF.Pow(2, Math.Clamp(ClearingStrength * PlanetNoise.Fractal(u, v, ClearingCells, 2, _atlas.Seed + 950) + 3 * (dense - 1), Openest, 0));
        for (int i = 0; i < chances.Length; i++)
        {
            float chance;
            if (Species[i].Habitat is { } habitat)
            {
                chance = habitat.Density * habitat.Likes(place);
                if (chance > 0)
                    chance *= MathF.Pow(2, Math.Clamp(RegionStrength * PlanetNoise.Fractal(u, v, RegionCells, 2, _atlas.Seed * 31 + _salts[i]), Rarest, Commonest));
            }
            // A species that says nothing about its climate grows in its biomes.
            else chance = Species[i].DensityIn(PlanetClimate.Classify(place.Temperature, place.Moisture, place.Slope, red: false));
            total += chances[i] = chance * dense;
        }
        // The trees of a giant forest stand in every climate and leave no clearings; what else grows there gets the room between them.
        float giants = 0;
        foreach (var species in Species) giants += species.Habitat?.InGiantForest(place) ?? 0;
        if (total + giants <= 0) return;
        float most = MathF.Max(0, MostTogether - giants), kept = total > most ? most / total * clearing : clearing;
        total = 0;
        for (int i = 0; i < chances.Length; i++)
            total += chances[i] = chances[i] * kept + (Species[i].Habitat?.InGiantForest(place) ?? 0);
        if (total < LeadingTrees) return;
        // Species that make the same land do it together.
        for (int i = 0; i < chances.Length; i++)
        {
            if (Species[i].Habitat?.Land is not { } own) continue;
            float part = 0;
            for (int j = 0; j < chances.Length; j++) if (Species[j].Habitat?.Land == own) part += chances[j];
            if (part < LeadingPart * total) continue;
            land = (byte)own;
            return;
        }
    }
}
