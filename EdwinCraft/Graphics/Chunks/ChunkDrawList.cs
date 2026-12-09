using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>Collects and orders the visible terrain meshes for one frame.</summary>
internal sealed class ChunkDrawList
{
    private readonly List<Entry> _entries = new();
    private Vector3 _forward;
    private float _extentAlongView;

    internal void Begin(Vector3 forward)
    {
        _entries.Clear();
        _forward = forward;
        var absolute = Vector3.Abs(forward);
        _extentAlongView = absolute.X + absolute.Y + absolute.Z;
    }

    internal void Add(BaseMesher chunk, bool inTarget, Vector3? wrapReference = null)
    {
        var coord = chunk.ChunkPosition;
        int halfSize = (ChunkData.ChunkSize / 2) << coord.LodLevel;
        Vector3 center = Frustum.GetChunkCenter(coord, halfSize, wrapReference);
        // The camera position contributes the same offset to every projected near bound.
        float depth = Vector3.Dot(center, _forward) - halfSize * _extentAlongView;
        _entries.Add(new(chunk, inTarget, depth, _entries.Count));
    }

    internal ReadOnlySpan<Entry> Sort()
    {
        var entries = CollectionsMarshal.AsSpan(_entries);
        entries.Sort();
        return entries;
    }

    internal readonly record struct Entry(BaseMesher Chunk, bool InTarget, float Depth, int Order) : IComparable<Entry>
    {
        public int CompareTo(Entry other)
        {
            int depth = Depth.CompareTo(other.Depth);
            return depth != 0 ? depth : Order.CompareTo(other.Order);
        }
    }
}
