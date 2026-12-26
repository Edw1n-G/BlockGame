using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Terrain;

namespace EdwinCraft.Core.Common;

/// <summary>
/// The doors around the viewer and how far each is open, for drawing. The blocks only know open and closed; the leaf
/// swings here. It also swings for people who walk through a closed door, which changes no block.
/// </summary>
public sealed class DoorSwings(World world, BlockRegistry registry)
{
    /// <summary>Doors farther away (in chunks) are not drawn.</summary>
    public const int ChunkRadius = 4;
    /// <summary>Seconds between two looks for new doors, and the time a leaf takes to swing.</summary>
    private const float ScanSeconds = 0.25f, SwingSeconds = 0.3f;
    /// <summary>How near someone must be for a closed door to open for them.</summary>
    private const float PersonDistance = 1.3f;

    private readonly ushort[] _blocks = Enumerable.Range(1, Math.Max(0, registry.BlockCount - 1)).Select(id => (ushort)id).Where(registry.IsDoor).ToArray();
    private readonly Dictionary<(int, int, int), (Door Door, float Swing)> _doors = [];
    private readonly HashSet<(int, int, int)> _seen = [];
    private readonly List<(int, int, int)> _keys = [];
    private float _untilScan;

    public IReadOnlyCollection<(Door Door, float Swing)> Doors => _doors.Values;

    /// <summary>Looks at the blocks again on the next update, after a door was used.</summary>
    public void Refresh() => _untilScan = 0;

    /// <param name="people">Feet of those who open doors by walking.</param>
    public void Update(float seconds, Vector3 viewer, IEnumerable<Vector3> people)
    {
        if (_blocks.Length == 0) return;
        _untilScan -= seconds;
        if (_untilScan <= 0)
        {
            _untilScan = ScanSeconds;
            Scan(viewer);
        }
        if (_doors.Count == 0) return;
        var walkers = people.ToList();
        _keys.Clear();
        _keys.AddRange(_doors.Keys);
        foreach (var key in _keys)
        {
            var (door, swing) = _doors[key];
            var middle = new Vector3(door.X + 0.5f, door.Y, door.Z + 0.5f);
            bool open = door.Open || walkers.Any(w => Vector3.DistanceSquared(w, middle) < PersonDistance * PersonDistance);
            float step = seconds / SwingSeconds;
            _doors[key] = (door, Math.Clamp(swing + (open ? step : -step), 0, 1));
        }
    }

    // For the blocks of chunks that keep them packed.
    private readonly ushort[] _buffer = new ushort[ChunkData.BlockCount];

    private void Scan(Vector3 viewer)
    {
        _seen.Clear();
        int cx = (int)MathF.Floor(viewer.X) >> 4, cy = (int)MathF.Floor(viewer.Y) >> 4, cz = (int)MathF.Floor(viewer.Z) >> 4;
        for (int x = cx - ChunkRadius; x <= cx + ChunkRadius; x++)
        for (int y = cy - ChunkRadius; y <= cy + ChunkRadius; y++)
        for (int z = cz - ChunkRadius; z <= cz + ChunkRadius; z++)
        {
            if (y is < short.MinValue or > short.MaxValue) continue;
            if (world.Provider.GetChunkData(new ChunkCoord(WorldWrap.Chunk(x, 0), y, WorldWrap.Chunk(z, 0), 0))?.ReadBlocks(_buffer) is not { } blocks) continue;
            for (int from = 0; ;)
            {
                int next = blocks.AsSpan(from).IndexOfAny(_blocks);
                if (next < 0) break;
                int index = from + next;
                from = index + 1;
                if (Door.At(x * 16 + (index >> 8), y * 16 + (index >> 4 & 15), z * 16 + (index & 15), world.GetBlockAt, registry) is not { } door) continue;
                var key = (door.X, door.Y, door.Z);
                if (!_seen.Add(key)) continue;
                _doors[key] = (door, _doors.TryGetValue(key, out var known) ? known.Swing : door.Open ? 1 : 0);
            }
        }
        _keys.Clear();
        _keys.AddRange(_doors.Keys);
        foreach (var key in _keys)
            if (!_seen.Contains(key)) _doors.Remove(key);
    }
}
