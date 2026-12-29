using System.Numerics;
using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Core.Terrain.Caverns;

/// <summary>
/// Every block of a cavern's rooms, built at once and then copied into the chunks they lie in, so what grows in it may
/// cross chunk borders. A pure function of the site.
/// </summary>
internal sealed class CavernVoxels
{
    /// <summary>The terrain stays as it is.</summary>
    public const ushort Leave = ushort.MaxValue;
    /// <summary>Rock around the cavern: where a flooded tunnel or a pocket of water runs, it is closed.</summary>
    public const ushort Closed = ushort.MaxValue - 1;
    /// <summary>Farthest an uneven wall reaches, as a share of the radius.</summary>
    public const float Rough = 1.16f;

    private readonly ushort[] _cells;
    private readonly int _x0, _y0, _z0, _sizeX, _sizeY, _sizeZ;
    private readonly CavernSite _site;

    public CavernVoxels(CavernSite site)
    {
        _site = site;
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        foreach (var room in site.Rooms)
        {
            var reach = new Vector3(CavernSite.Reach(room.Radius.X), CavernSite.Reach(room.Radius.Y), CavernSite.Reach(room.Radius.Z));
            low = Vector3.Min(low, room.Middle - reach);
            high = Vector3.Max(high, room.Middle + reach);
        }
        (_x0, _y0, _z0) = ((int)MathF.Floor(low.X), (int)MathF.Floor(low.Y), (int)MathF.Floor(low.Z));
        (_sizeX, _sizeY, _sizeZ) = ((int)MathF.Floor(high.X) - _x0 + 1, (int)MathF.Floor(high.Y) - _y0 + 1, (int)MathF.Floor(high.Z) - _z0 + 1);
        _cells = new ushort[_sizeX * _sizeY * _sizeZ];
        Array.Fill(_cells, Leave);
        Hollow();
        var way = OpenWay();
        Close();
        Cover();
        Grow(way);
        Fill();
    }

    private int Index(int x, int y, int z) => (x * _sizeY + y) * _sizeZ + z;
    private bool Inside(int x, int y, int z) => (uint)x < _sizeX && (uint)y < _sizeY && (uint)z < _sizeZ;
    private bool IsOpen(int x, int y, int z) => Inside(x, y, z) && _cells[Index(x, y, z)] == 0;

    /// <summary>The block at a world position (see <see cref="Leave"/> and <see cref="Closed"/>).</summary>
    public ushort At(int x, int y, int z) => Inside(x - _x0, y - _y0, z - _z0) ? _cells[Index(x - _x0, y - _y0, z - _z0)] : Leave;

    /// <summary>Copies the part that lies in the chunk at (cx, cy, cz).</summary>
    public void Place(ushort[] blocks, int cx, int cy, int cz, ushort stone, Func<ushort, bool> isSolid)
    {
        for (int x = Math.Max(cx, _x0); x < Math.Min(cx + 16, _x0 + _sizeX); x++)
        for (int y = Math.Max(cy, _y0); y < Math.Min(cy + 16, _y0 + _sizeY); y++)
        for (int z = Math.Max(cz, _z0); z < Math.Min(cz + 16, _z0 + _sizeZ); z++)
        {
            ushort cell = _cells[Index(x - _x0, y - _y0, z - _z0)];
            if (cell == Leave) continue;
            ref ushort block = ref blocks[ChunkData.ToIndex(x - cx, y - cy, z - cz)];
            if (cell != Closed) block = cell;
            else if (y < TerrainGenerator.SeaLevel && !isSolid(block)) block = stone;
        }
    }

    // The rooms: uneven ellipsoids above a gently rolling floor.
    private void Hollow()
    {
        // The floor is level where the way starts, so nobody has to climb onto it.
        var level = _site.Way.TakeWhile(p => p.Y == _site.Way[0].Y).Select(p => new Vector2(p.X, p.Z)).ToArray();
        for (int x = 0; x < _sizeX; x++)
        for (int z = 0; z < _sizeZ; z++)
        {
            float wx = _x0 + x + 0.5f, wz = _z0 + z + 0.5f;
            float roll = (CaveCarver.ValueNoise(_site.Seed ^ 0x3F10, wx / 11, 0, wz / 11) - 0.5f) * 7;
            float off = float.MaxValue;
            foreach (var p in level) off = MathF.Min(off, Vector2.Distance(p, new Vector2(wx, wz)));
            roll *= Math.Clamp((off - 3) / 8, 0, 1);
            int floor = (int)MathF.Round(_site.FloorY + roll);
            for (int y = Math.Max(0, floor + 1 - _y0); y < _sizeY; y++)
            {
                float wy = _y0 + y + 0.5f, nearest = float.MaxValue;
                foreach (var room in _site.Rooms) nearest = MathF.Min(nearest, room.Distance(new Vector3(wx, wy, wz)));
                if (nearest >= Rough) continue;
                float wall = 2 - Rough + (Rough - 1) * 2 * CaveCarver.ValueNoise(_site.Seed ^ 0x77A1, wx / 7, wy / 6, wz / 7);
                if (nearest < wall) _cells[Index(x, y, z)] = 0;
            }
        }
    }

    // Opens the way where it leaves the rooms, and returns the cells to keep free of anything that grows.
    private HashSet<int> OpenWay()
    {
        var keep = new HashSet<int>();
        foreach (var p in _site.Way)
        {
            const float clear = CavernSite.WayRadius + 1;
            for (int x = (int)MathF.Floor(p.X - clear) - _x0; x <= (int)MathF.Floor(p.X + clear) - _x0; x++)
            for (int y = (int)MathF.Floor(p.Y - clear) - _y0; y <= (int)MathF.Floor(p.Y + clear) - _y0; y++)
            for (int z = (int)MathF.Floor(p.Z - clear) - _z0; z <= (int)MathF.Floor(p.Z + clear) - _z0; z++)
            {
                if (!Inside(x, y, z)) continue;
                float d = Vector3.Distance(p, new Vector3(_x0 + x + 0.5f, _y0 + y + 0.5f, _z0 + z + 0.5f));
                if (d <= clear) keep.Add(Index(x, y, z));
                if (d <= CavernSite.WayRadius) _cells[Index(x, y, z)] = 0;
            }
        }
        return keep;
    }

    private void Close()
    {
        const int r = CavernSite.Shell;
        for (int x = 0; x < _sizeX; x++)
        for (int y = 0; y < _sizeY; y++)
        for (int z = 0; z < _sizeZ; z++)
        {
            // Only cells at the wall have closed neighbors left to mark.
            if (_cells[Index(x, y, z)] != 0 || IsOpen(x - 1, y, z) && IsOpen(x + 1, y, z) && IsOpen(x, y - 1, z)
                && IsOpen(x, y + 1, z) && IsOpen(x, y, z - 1) && IsOpen(x, y, z + 1)) continue;
            for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
            for (int dz = -r; dz <= r; dz++)
                if (Inside(x + dx, y + dy, z + dz) && _cells[Index(x + dx, y + dy, z + dz)] == Leave) _cells[Index(x + dx, y + dy, z + dz)] = Closed;
        }
    }

    // Moss, ice and the like, in patches on the floor and on the walls.
    private void Cover()
    {
        var (floor, wall, d) = (_site.Cavern.Floor, _site.Cavern.Wall, _site.Cavern.Definition);
        if (floor == 0 && wall == 0) return;
        for (int x = 0; x < _sizeX; x++)
        for (int y = 0; y < _sizeY; y++)
        for (int z = 0; z < _sizeZ; z++)
        {
            if (_cells[Index(x, y, z)] != Closed) continue;
            bool isFloor = IsOpen(x, y + 1, z);
            var (block, share) = isFloor ? (floor, d.FloorShare) : (wall, d.WallShare);
            if (block == 0 || !isFloor && !IsOpen(x, y - 1, z) && !IsOpen(x - 1, y, z) && !IsOpen(x + 1, y, z) && !IsOpen(x, y, z - 1) && !IsOpen(x, y, z + 1)) continue;
            // The noise rarely comes near 0 or 1, so the shares are stretched to where it lies.
            float patch = CaveCarver.ValueNoise(_site.Seed ^ (isFloor ? 0x51 : 0x52), (_x0 + x) / 5f, (_y0 + y) / 5f, (_z0 + z) / 5f);
            if (patch < 0.1f + share * 0.9f) _cells[Index(x, y, z)] = block;
        }
    }

    private void Grow(HashSet<int> keep)
    {
        var random = new Rolls((ulong)(uint)_site.Seed * 0x9E3779B97F4A7C15UL);
        foreach (var (growth, block, stem) in _site.Cavern.Growths)
            for (int x = 1; x < _sizeX - 1; x++)
            for (int z = 1; z < _sizeZ - 1; z++)
            {
                if (random.Next01() >= growth.Chance) continue;
                bool hang = growth.Ceiling && growth.Kind != GrowthKind.Mushroom && random.Next01() < 0.5f;
                // The lowest floor of the column, and the ceiling above it.
                int low = 0;
                while (low < _sizeY && !IsOpen(x, low, z)) low++;
                int high = low;
                while (high < _sizeY && IsOpen(x, high, z)) high++;
                int room = high - low, length = growth.MinLength + (int)(random.Next01() * (growth.MaxLength - growth.MinLength + 1));
                if (room < 4 || keep.Contains(Index(x, low, z))) continue;
                int up = hang ? -1 : 1, root = hang ? high - 1 : low;
                switch (growth.Kind)
                {
                    case GrowthKind.Spike: Spike(x, root, z, up, Math.Min(length, room * 2 / 3), block, keep); break;
                    case GrowthKind.Crystal: Crystal(ref random, x, root, z, up, Math.Min(length, room * 2 / 3), growth.Width, block, keep); break;
                    case GrowthKind.Mushroom when length + 2 < room && _y0 + low > PoolY: Mushroom(x, low, z, length, block, stem, keep); break;
                }
            }
    }

    private void Put(int x, int y, int z, ushort block, HashSet<int> keep)
    {
        if (IsOpen(x, y, z) && !keep.Contains(Index(x, y, z))) _cells[Index(x, y, z)] = block;
    }

    private void Spike(int x, int y, int z, int up, int length, ushort block, HashSet<int> keep)
    {
        for (int i = 0; i < length; i++) Put(x, y + up * i, z, block, keep);
        if (length < 4) return;
        // A thick foot; it follows the ground, which may be lower or higher beside the middle.
        for (int side = 0; side < 4; side++)
        {
            var (sx, sz) = (x + (side == 0 ? 1 : side == 1 ? -1 : 0), z + (side == 2 ? 1 : side == 3 ? -1 : 0));
            for (int i = -2; i < length / 3 + (side & 1); i++) Put(sx, y + up * i, sz, block, keep);
        }
    }

    private void Crystal(ref Rolls random, int x, int y, int z, int up, int length, int width, ushort block, HashSet<int> keep)
    {
        int shards = 2 + (int)(random.Next01() * 3);
        for (int s = 0; s < shards; s++)
        {
            // The first stands nearly upright, the others lean away from it and are shorter.
            float lean = s == 0 ? random.Next01() * 0.25f : 0.4f + random.Next01() * 0.5f, turn = random.Next01() * MathF.Tau;
            float reach = s == 0 ? length : length * (0.4f + random.Next01() * 0.4f);
            var step = Vector3.Normalize(new Vector3(MathF.Cos(turn) * lean, up, MathF.Sin(turn) * lean));
            for (float t = 0; t < reach; t += 0.5f)
            {
                var p = new Vector3(x + 0.5f, y + 0.5f, z + 0.5f) + step * t;
                float thick = (width - 1) * 0.5f * (1 - t / reach) * (s == 0 ? 1 : 0.7f);
                for (int dx = (int)MathF.Floor(p.X - thick); dx <= (int)MathF.Floor(p.X + thick); dx++)
                for (int dz = (int)MathF.Floor(p.Z - thick); dz <= (int)MathF.Floor(p.Z + thick); dz++)
                    if (thick < 1 || MathF.Abs(dx + 0.5f - p.X) + MathF.Abs(dz + 0.5f - p.Z) <= thick * 1.5f) Put(dx, (int)MathF.Floor(p.Y), dz, block, keep);
            }
        }
    }

    private void Mushroom(int x, int y, int z, int height, ushort cap, ushort stem, HashSet<int> keep)
    {
        for (int i = 0; i < height; i++) Put(x, y + i, z, stem, keep);
        if (_cells[Index(x, y + height - 1, z)] != stem) return; // The way down cut it off.
        int radius = Math.Clamp(height / 2, 1, 3);
        for (int dx = -radius; dx <= radius; dx++)
        for (int dz = -radius; dz <= radius; dz++)
        {
            float d = MathF.Sqrt(dx * dx + dz * dz);
            if (d > radius + 0.4f) continue;
            // The rim hangs one block lower than the middle.
            Put(x + dx, y + height - (d > radius - 0.6f ? 1 : 0), z + dz, cap, keep);
        }
    }

    private int PoolY => _site.Cavern.Pool == 0 ? int.MinValue : _site.FloorY + _site.Cavern.Definition.PoolLevel;

    private void Fill()
    {
        if (_site.Cavern.Pool == 0) return;
        for (int x = 0; x < _sizeX; x++)
        for (int y = 0; y <= Math.Min(_sizeY - 1, PoolY - _y0); y++)
        for (int z = 0; z < _sizeZ; z++)
            if (_cells[Index(x, y, z)] == 0) _cells[Index(x, y, z)] = _site.Cavern.Pool;
    }

    // SplitMix64, the same on every machine.
    private struct Rolls(ulong state)
    {
        private ulong _state = state;
        public float Next01()
        {
            ulong z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return ((z ^ (z >> 31)) >> 40) / (float)(1 << 24);
        }
    }
}
