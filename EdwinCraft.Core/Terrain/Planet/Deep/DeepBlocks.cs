using System.Numerics;
using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Terrain.Planet.Deep;

/// <summary>
/// Puts the deep world of a <see cref="DeepMap"/> into blocks, on every level of detail from the same shapes: closed rock, the
/// hollow with its water, mushrooms and crystals, and the hall of the boss sea with the stairs down. Thread safe.
/// </summary>
internal sealed class DeepBlocks
{
    // So many blocks apart lie the places where a mushroom or crystal may stand.
    private const int MushroomEvery = 17, CrystalEvery = 23;
    private const float WidestCap = 7.5f, HighestMushroom = 24, LongestCrystal = 16;
    // Rock that is nowhere open looks the same on both sides of this border, so nobody sees it.
    private const float WallOfRock = 24;

    private readonly ushort _closed, _stone, _hard, _soil, _sand, _water, _stem, _cap, _crystal;

    public DeepMap Map { get; }

    private DeepBlocks(DeepMap map, BlockRegistry registry, ushort water)
    {
        (Map, _water) = (map, water);
        _closed = registry.GetRoleBlock(BlockRoles.ClosedRock);
        _stone = registry.RequireRoleBlock(BlockRoles.Stone);
        _hard = registry.GetRoleBlock(BlockRoles.HardRock) is var hard and not 0 ? hard : _stone;
        _soil = registry.GetRoleBlock(BlockRoles.DeepSoil) is var soil and not 0 ? soil : _stone;
        _sand = registry.GetRoleBlock(BlockRoles.Sand) is var sand and not 0 ? sand : _stone;
        _stem = registry.GetRoleBlock(BlockRoles.DeepStem);
        _cap = registry.GetRoleBlock(BlockRoles.DeepCap);
        _crystal = registry.GetRoleBlock(BlockRoles.DeepCrystal);
    }

    /// <summary>Null where the planet has no deep world or the content no rock that closes it.</summary>
    public static DeepBlocks? Of(PlanetAtlas atlas, BlockRegistry registry, ushort water) =>
        registry.GetRoleBlock(BlockRoles.ClosedRock) != 0 && atlas.Deep is { } map ? new DeepBlocks(map, registry, water) : null;

    /// <summary>Whether a cube of blocks may hold anything of the deep world but closed rock.</summary>
    /// <param name="below">Whether what lies below the closed rock counts; the hall of the sea above it always does.</param>
    public bool MayShapeIn(int startX, int startY, int startZ, int size, bool below = true) =>
        below && startY < DeepMap.Plate && startY + size > DeepMap.Bottom && Map.MayBeDeep(startX, startZ, size)
        || startY < DeepMap.SeaTop && startY + size > DeepMap.Foot && Map.MayBeSea(startX, startZ, size);

    /// <summary>
    /// Puts its part into a cube of cells (x * size² + y * size + z), over whatever is there. False when nothing of it lies there.
    /// </summary>
    public bool Place(Span<ushort> cells, int size, int startX, int startY, int startZ, int step, bool below = true)
    {
        int length = size * step;
        bool any = false;
        if (below && startY < DeepMap.Plate)
        {
            any = true;
            bool open = startY < DeepMap.PlateBottom && startY + length > DeepMap.Bottom && Map.MayBeDeep(startX, startZ, length);
            for (int x = 0; x < size; x++)
            for (int z = 0; z < size; z++)
            {
                int i = x * size * size + z;
                var column = open ? Map.At(startX + x * step, startZ + z * step) : new DeepColumn(float.MinValue, 0, 0, PlanetWater.None, false);
                for (int y = startY; y < Math.Min(DeepMap.Plate, startY + length); y += step, i += size)
                    cells[i] = y >= DeepMap.PlateBottom || y < DeepMap.Bottom + 16 || column.Edge < -WallOfRock ? _closed : Block(column, y, step);
            }
            if (open) Grow(cells, size, startX, startY, startZ, step);
        }
        if (startY < DeepMap.SeaTop && startY + length > DeepMap.Foot && Map.MayBeSea(startX, startZ, length))
        {
            any = true;
            PlaceSea(cells, size, startX, startY, startZ, step);
        }
        return any;
    }

    private ushort Block(in DeepColumn column, int y, int step)
    {
        float middle = y + 0.5f, floor = column.Floor;
        if (!column.IsOpen || middle > column.Ceiling) return _stone;
        // Far levels are too coarse for the bed below the water.
        bool wet = column.Water != PlanetWater.None;
        if (step > 1 && wet) floor = MathF.Max(floor, column.Water - 0.5f);
        if (middle >= floor) return y < column.Water || column.Falls ? _water : (ushort)0;
        if (step > 1 && wet && middle + step >= floor) return _water;
        if (middle + step >= floor) return floor < DeepMap.Lakes + 2.5f || wet ? _sand : _soil;
        return _stone;
    }

    // ---- What grows there ----

    private void Grow(Span<ushort> cells, int size, int startX, int startY, int startZ, int step)
    {
        int length = size * step;
        var corner = Map.From(Map.Middle, startX, startZ);
        if (_cap != 0 && _stem != 0)
            foreach (var (cell, at) in Around(corner, length, MushroomEvery, WidestCap, 40))
            {
                // They stand in groves.
                if (Roll(cell, 41) > 0.1f + 0.75f * Math.Clamp(Map.Noise(at, 128, 2, 42) * 2.5f, 0, 1)) continue;
                float height = 5 + (HighestMushroom - 5) * MathF.Pow(Roll(cell, 43), 2.5f), cap = 2.2f + height / HighestMushroom * (WidestCap - 2.2f), thick = 0.6f + height / 20;
                if (Ground(at, height + 5) is not (var ground and > int.MinValue) || ground > startY + length || ground + height + 2 < startY) continue;
                for (int x = First(at.X - cap - corner.X); x < size && x * step + corner.X <= at.X + cap; x++)
                for (int z = First(at.Y - cap - corner.Y); z < size && z * step + corner.Y <= at.Y + cap; z++)
                {
                    float away = Vector2.Distance(corner + step * new Vector2(x, z), at);
                    if (away > cap) continue;
                    float over = ground + height - 0.35f * away * away / cap, under = over - 1.2f - 0.25f * (cap - away);
                    for (int y = 0; y < size; y++)
                    {
                        float middle = startY + y * step + 0.5f;
                        ref ushort block = ref cells[(x * size + y) * size + z];
                        if (block != 0) continue;
                        if (middle <= over && middle >= MathF.Min(under, over - step * 0.99f)) block = _cap;
                        else if (away < MathF.Max(thick, step * 0.5f) && middle >= ground && middle < over) block = _stem;
                    }
                }
            }
        if (_crystal == 0) return;
        foreach (var (cell, at) in Around(corner, length, CrystalEvery, 4, 50))
        {
            if (Roll(cell, 51) > 0.16f) continue;
            bool hangs = Roll(cell, 52) < 0.6f;
            float tall = 4 + (LongestCrystal - 4) * Roll(cell, 53) * Roll(cell, 54), thick = 0.8f + tall / 9;
            var column = Map.At(Map.Middle.X + at.X, Map.Middle.Y + at.Y);
            if (!column.IsOpen || column.Ceiling - column.Floor < tall + 8 || !hangs && column.Water != PlanetWater.None) continue;
            // It leans a little.
            var lean = new Vector2(Roll(cell, 55) - 0.5f, Roll(cell, 56) - 0.5f) * 0.6f;
            float foot = hangs ? column.Ceiling + 1 : column.Floor - 1, sign = hangs ? -1 : 1;
            for (int y = Math.Max(0, First(MathF.Min(foot, foot + sign * tall) - startY)); y < size; y++)
            {
                float done = (startY + y * step + 0.5f - foot) * sign;
                if (done < 0 || done > tall) { if (!hangs && done > tall || hangs && done < 0) break; continue; }
                var middle = at + done * lean;
                float half = MathF.Max(thick * (1 - 0.8f * done / tall), step * 0.5f);
                for (int x = First(middle.X - half - corner.X); x < size && x * step + corner.X <= middle.X + half; x++)
                for (int z = First(middle.Y - half - corner.Y); z < size && z * step + corner.Y <= middle.Y + half; z++)
                    if (Vector2.DistanceSquared(corner + step * new Vector2(x, z), middle) <= half * half) cells[(x * size + y) * size + z] = _crystal;
            }
        }

        int First(float way) => Math.Max(0, (int)MathF.Ceiling(way / step));
        // Lowest free height on level, dry ground with room above it.
        int Ground(Vector2 at, float room)
        {
            var column = Map.At(Map.Middle.X + at.X, Map.Middle.Y + at.Y);
            return column.IsOpen && column.Water == PlanetWater.None && !column.Falls && column.Ceiling - column.Floor > room ? (int)MathF.Ceiling(column.Floor - 0.5f) : int.MinValue;
        }
    }

    // The places of a lattice whose things may reach into a square, each a little beside its point.
    private IEnumerable<(int Cell, Vector2 At)> Around(Vector2 corner, int length, int every, float reach, int salt)
    {
        int x0 = (int)MathF.Floor((corner.X - reach) / every) - 1, x1 = (int)MathF.Floor((corner.X + length + reach) / every) + 1;
        int z0 = (int)MathF.Floor((corner.Y - reach) / every) - 1, z1 = (int)MathF.Floor((corner.Y + length + reach) / every) + 1;
        for (int x = x0; x <= x1; x++)
        for (int z = z0; z <= z1; z++)
        {
            int cell = x * 4096 + z;
            var at = every * new Vector2(x + 0.15f + 0.7f * Roll(cell, salt), z + 0.15f + 0.7f * Roll(cell, salt + 200));
            if (at.X + reach >= corner.X && at.X - reach <= corner.X + length && at.Y + reach >= corner.Y && at.Y - reach <= corner.Y + length) yield return (cell, at);
        }
    }

    private float Roll(int cell, int salt) => PlanetNoise.Random(cell, salt, Map.Seed);

    // ---- The boss sea and the stairs ----

    private void PlaceSea(Span<ushort> cells, int size, int startX, int startY, int startZ, int step)
    {
        const float wall = 1.06f;
        for (int x = 0; x < size; x++)
        for (int z = 0; z < size; z++)
        {
            var at = Map.From(Map.Sea, startX + x * step, startZ + z * step);
            float away = at.Length();
            if (away > DeepMap.SeaWidest) continue;
            var column = Map.SeaAt(at);
            for (int y = startY, i = x * size * size + z; y < startY + size * step; y += step, i += size)
            {
                if (y is >= DeepMap.SeaBottom and < DeepMap.SeaTop && column.Side < wall) cells[i] = InSea(column, away, y, step);
                // Nobody digs around the gate into the stairs.
                else if (away < DeepMap.Core && y is >= DeepMap.Plate and < DeepMap.SeaBottom) cells[i] = _closed;
                // Far away a mouth this small would only flicker.
                if (step > 2 || away > 125) continue;
                var stair = Map.StairAt(at, y);
                if (stair == DeepMap.Stair.Open) cells[i] = 0;
                else if (stair == DeepMap.Stair.Light && _crystal != 0) cells[i] = _crystal;
            }
            // Two crystals show the gate from the shore.
            if (_crystal == 0 || Vector2.Dot(at, -Map.Outwards) is not (> 36 and < 39) || MathF.Abs(Vector2.Dot(at, new Vector2(-Map.Outwards.Y, Map.Outwards.X))) is not (> 4 and < 6.5f)) continue;
            for (int y = Math.Max(startY, DeepMap.Shore - 2), i = x * size * size + (y - startY) / step * size + z; y < Math.Min(startY + size * step, DeepMap.Shore + 7); y += step, i += size) cells[i] = _crystal;
        }
    }

    private ushort InSea(in SeaColumn column, float away, int y, int step)
    {
        float middle = y + 0.5f, floor = column.Floor;
        if (middle > column.Ceiling) return middle < column.Ceiling + 5 || column.Side > 0.9f ? _hard : _stone;
        if (step > 1 && floor < DeepMap.SeaLevel) floor = DeepMap.SeaLevel - 0.5f;
        if (middle >= floor) return y < DeepMap.SeaLevel || column.Falls ? _water : (ushort)0;
        if (step > 1 && column.Floor < DeepMap.SeaLevel && middle + step >= floor) return _water;
        if (away < DeepMap.Core) return _closed;
        // Two blocks of it, or the rock would show on the slopes.
        return middle + 2 * step >= floor && column.Side < 0.97f ? _sand : _hard;
    }
}
