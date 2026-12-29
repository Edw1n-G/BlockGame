using System.Numerics;

namespace EdwinCraft.Core.Terrain.Planet;

/// <summary>One floating island: rolling land above, a ragged point of rock below.</summary>
/// <param name="X">Its middle, as <paramref name="Z"/>, in canonical blocks.</param>
/// <param name="Top">Average height of its land.</param>
/// <param name="Radius">Average distance of its rim from the middle.</param>
/// <param name="Depth">Blocks from its land down to the tip.</param>
internal readonly record struct Island(float X, float Z, float Top, float Radius, float Depth)
{
    /// <summary>No part of it, nor of the open air that belongs to it, is farther from its middle.</summary>
    public float Reach => Radius * 1.7f;
    public float Lowest => Top - Depth - 12;
    public float Highest => Top + 12;
}

/// <summary>
/// The floating islands of a planet. Crystal grows in the rock where plates collide and pushes it upwards, so the
/// <see cref="Wonders"/> put them above high ground on such borders: a large island with smaller ones around it. They are
/// two heights per column, the land above and the rock below, which costs next to nothing where there is none. Thread safe.
/// </summary>
internal sealed class PlanetIslands
{
    /// <summary>What a column without an island has as both heights.</summary>
    public static readonly (float Low, float High) None = (float.PositiveInfinity, float.NegativeInfinity);

    private const int CellBits = 7, Cell = 1 << CellBits;
    /// <summary>Blocks of air between the highest ground nearby and the tip of an island.</summary>
    private const float AboveGround = 24;
    /// <summary>The highest land, so that trees and people have room below the ceiling of the world.</summary>
    private const float HighestTop = 600;

    private readonly PlanetAtlas _atlas;
    private readonly float _period;
    private readonly Dictionary<(int X, int Z), List<int>> _cells = [];

    public PlanetIslands(PlanetAtlas atlas)
    {
        (_atlas, _period) = (atlas, atlas.Grid.Period);
        var all = new List<Island>();
        var middles = new List<Island>();
        foreach (var place in atlas.Places)
        {
            if (place.Kind != PlaceKind.FloatingIslands) continue;
            var group = GroupAt(place.Point);
            middles.Add(group[0]);
            all.AddRange(group);
        }
        (All, Middles) = (all, middles);
        for (int i = 0; i < all.Count; i++)
        {
            var island = all[i];
            for (int x = Down(island.X - island.Reach); x <= Down(island.X + island.Reach); x++)
            for (int z = Down(island.Z - island.Reach); z <= Down(island.Z + island.Reach); z++)
            {
                var cell = (Down(Canonical(x * Cell)), Down(Canonical(z * Cell)));
                if (!_cells.TryGetValue(cell, out var list)) _cells[cell] = list = [];
                if (!list.Contains(i)) list.Add(i);
            }
        }
    }

    public IReadOnlyList<Island> All { get; }
    /// <summary>The large island of every group.</summary>
    public IReadOnlyList<Island> Middles { get; }

    private static int Down(float block) => (int)MathF.Floor(block) >> CellBits;
    public float Canonical(float block) => block - _period * MathF.Floor((block + _period / 2) / _period);
    /// <summary>A way along one axis, the short way around the planet.</summary>
    public float Short(float way) => way - _period * MathF.Round(way / _period);

    private List<Island> GroupAt(int point)
    {
        var (x, z) = _atlas.Grid.Block(point);
        int salt = 0;
        float Roll() => PlanetNoise.Random(point, salt++, _atlas.Seed + 1200);
        float radius = 52 + 24 * Roll();
        var group = new List<Island> { Hang(x, z, radius, radius * (0.9f + 0.3f * Roll()), 15 + 40 * Roll()) };
        int wanted = 5 + (int)(4 * Roll());
        for (int attempt = 0; attempt < 40 && group.Count <= wanted; attempt++)
        {
            float small = 9 + 19 * Roll() * Roll(), turn = MathF.Tau * Roll(), away = radius * 1.3f + small * 1.4f + 60 * Roll();
            var (sin, cos) = MathF.SinCos(turn);
            float px = Canonical(x + cos * away), pz = Canonical(z + sin * away);
            if (group.Skip(1).Any(other => new Vector2(Short(other.X - px), Short(other.Z - pz)).Length() < (other.Radius + small) * 1.5f)) continue;
            // Around the height of the large one, but never in the ground.
            var island = Hang(px, pz, small, small * (1.1f + 0.7f * Roll()), 0);
            group.Add(island with { Top = Math.Clamp(group[0].Top - 45 + 70 * Roll(), island.Top, HighestTop) });
        }
        return group;
    }

    private Island Hang(float x, float z, float radius, float depth, float higher)
    {
        float ground = 0;
        int reach = (int)(radius * 1.4f / _atlas.Grid.Spacing) + 1, middle = _atlas.Grid.PointAt(x, z);
        for (int row = -reach; row <= reach; row++)
        for (int column = -reach; column <= reach; column++)
            ground = MathF.Max(ground, _atlas.HeightAt(_atlas.Grid.Offset(middle, column, row)));
        return new Island(x, z, MathF.Min(HighestTop, ground + AboveGround + depth + higher), radius, depth);
    }

    /// <summary>Whether an island may reach into a box. For columns alone, leave the heights out.</summary>
    public bool Meets(int startX, int startZ, int length, float lowest = float.NegativeInfinity, float highest = float.PositiveInfinity)
    {
        float half = length / 2f;
        foreach (var island in All)
            if (MathF.Abs(Short(island.X - startX - half)) <= island.Reach + half && MathF.Abs(Short(island.Z - startZ - half)) <= island.Reach + half
                && island.Lowest <= highest && island.Highest >= lowest) return true;
        return false;
    }

    /// <summary>
    /// The lower and upper side of the island at a column; <see cref="None"/> where none is near. Beside the rim the lower
    /// one lies above the upper one, the more the farther away.
    /// </summary>
    public (float Low, float High) At(float x, float z)
    {
        if (!_cells.TryGetValue((Down(Canonical(x)), Down(Canonical(z))), out var near)) return None;
        var best = None;
        float most = -1;
        foreach (int i in near)
        {
            var island = All[i];
            float dx = Short(x - island.X), dz = Short(z - island.Z), distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance > island.Reach) continue;
            float rim = island.Radius * (1 + 0.45f * Noise(x, z, 64, 60) + 0.18f * Noise(x, z, 16, 61));
            float inside = 1 - distance * distance / (rim * rim);
            if (inside <= most) continue;
            most = inside;
            float high = island.Top + 5 * Noise(x, z, 64, 62) + 1.5f * Noise(x, z, 32, 63);
            if (inside <= 0)
            {
                best = (high - inside * 24, high);
                continue;
            }
            // The land bends down at the rim; below, spikes hang from a cone.
            float spikes = 1 - 1.6f * MathF.Abs(Noise(x, z, 16, 64)), middle = inside * inside;
            float rock = island.Depth * (0.16f * MathF.Sqrt(inside) + 0.84f * middle * (0.45f + 0.55f * Math.Clamp(spikes, 0, 1)));
            high -= 3 * MathF.Pow(1 - inside, 4);
            best = (high - 1.5f - rock, high);
        }
        return best;
    }

    /// <summary>Whether a column lies on an island.</summary>
    public bool Covers(float x, float z) => At(x, z) is var (low, high) && low < high;

    /// <summary>The density of an island in blocks, as <see cref="PlanetGround"/> counts it.</summary>
    public static float Density((float Low, float High) island, float y) => MathF.Max(y - island.High, island.Low - y);

    /// <summary>How thick the crystal is that shows on the lower side at a column, in blocks: it comes in patches, most on the spikes.</summary>
    public int CrystalAt(int x, int z) => Math.Clamp((int)(12 * (Noise(x, z, 8, 65) + 0.25f * (1 - 5 * MathF.Abs(Noise(x, z, 16, 64)))) - 1.6f), 0, 4);

    private float Noise(float x, float z, int length, int salt) =>
        PlanetNoise.Fractal((x + _period / 2) / _period, (z + _period / 2) / _period, (int)_period / length, 1, _atlas.Seed + salt);
}
