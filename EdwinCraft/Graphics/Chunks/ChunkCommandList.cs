using System.Runtime.InteropServices;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Graphics.Chunks;

// Non-indexed indirect commands contain four uints, unlike the 20-byte indexed form.
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct MeshDrawCommand(uint Count, uint InstanceCount, uint First, uint BaseInstance);

/// <summary>Reusable CPU command staging, separate from allocation, culling and GL submission.</summary>
internal sealed class ChunkCommandList(int pageFaces)
{
    internal sealed class Batch(int slabId, int capacity)
    {
        internal int SlabId { get; } = slabId;
        internal List<MeshDrawCommand> Commands { get; } = new(capacity);
    }

    private readonly Dictionary<int, Batch> _batches = new();
    private readonly List<Batch> _visible = new();
    internal ReadOnlySpan<Batch> Visible => CollectionsMarshal.AsSpan(_visible);
    internal void Register(int slabId, int pages) => _batches.Add(slabId, new(slabId, pages));
    internal void Remove(int slabId) => _batches.Remove(slabId);

    internal void Begin()
    {
        foreach (var batch in _visible) batch.Commands.Clear();
        _visible.Clear();
    }

    /// <summary>Call in front-to-back chunk order. Slabs are submitted by their first (nearest) visible chunk.</summary>
    internal void Add(MeshPageAllocator.Allocation allocation, int slot)
    {
        foreach (var run in allocation.Runs)
        {
            var batch = _batches[run.SlabId];
            if (batch.Commands.Count == 0) _visible.Add(batch);
            batch.Commands.Add(new(checked((uint)run.UsedFaces * 6), 1,
                checked((uint)run.FirstPage * (uint)pageFaces * 6), checked((uint)slot)));
        }
    }
}
