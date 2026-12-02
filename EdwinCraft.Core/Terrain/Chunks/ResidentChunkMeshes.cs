using System.Collections.Concurrent;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Tracks resident meshes by coordinate and exposes a dense frame snapshot.</summary>
internal sealed class ResidentChunkMeshes(object lifetimeGate)
{
    private readonly ConcurrentDictionary<ChunkCoord, BaseMesher> _byCoordinate = new();
    private readonly List<BaseMesher> _dense = new();
    private BaseMesher[] _snapshot = [];
    private int _snapshotCount;
    private volatile bool _snapshotDirty;

    internal IReadOnlyDictionary<ChunkCoord, BaseMesher> ByCoordinate => _byCoordinate;

    // The provider holds the lifetime gate across mesh publication and retirement.
    internal BaseMesher? Publish(BaseMesher mesh)
    {
        if (_byCoordinate.TryGetValue(mesh.ChunkPosition, out var previous))
        {
            if (ReferenceEquals(previous, mesh)) return null;
            mesh.ResidentSlot = previous.ResidentSlot;
            _dense[mesh.ResidentSlot] = mesh;
        }
        else
        {
            mesh.ResidentSlot = _dense.Count;
            _dense.Add(mesh);
        }

        _byCoordinate[mesh.ChunkPosition] = mesh;
        _snapshotDirty = true;
        return previous;
    }

    internal BaseMesher? Remove(ChunkCoord coord)
    {
        if (!_byCoordinate.TryRemove(coord, out var removed)) return null;

        int lastSlot = _dense.Count - 1;
        var lastMesh = _dense[lastSlot];
        _dense[removed.ResidentSlot] = lastMesh;
        lastMesh.ResidentSlot = removed.ResidentSlot;
        _dense.RemoveAt(lastSlot);
        _snapshotDirty = true;
        return removed;
    }

    /// <summary>Gets the graphics thread's frame view, valid until the next call or shutdown.</summary>
    internal ReadOnlySpan<BaseMesher> GetFrameSnapshot()
    {
        if (_snapshotDirty)
        {
            lock (lifetimeGate)
            {
                int count = _dense.Count;
                if (_snapshot.Length < count)
                    _snapshot = new BaseMesher[Math.Max(count, _snapshot.Length * 2)];

                _dense.CopyTo(_snapshot);
                if (_snapshotCount > count)
                    Array.Clear(_snapshot, count, _snapshotCount - count);

                _snapshotCount = count;
                _snapshotDirty = false;
            }
        }

        return _snapshot.AsSpan(0, _snapshotCount);
    }

    internal void Clear()
    {
        _byCoordinate.Clear();
        _dense.Clear();
        _snapshot = [];
        _snapshotCount = 0;
        _snapshotDirty = false;
    }
}
