using System.Runtime.InteropServices;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;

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

    /// <summary>Face records in the commands since <see cref="Begin"/>.</summary>
    internal long Faces { get; private set; }

    internal void Begin()
    {
        Faces = 0;
        foreach (var batch in _visible) batch.Commands.Clear();
        _visible.Clear();
    }

    /// <summary>Call in front-to-back chunk order. Slabs are submitted by their first (nearest) visible chunk.</summary>
    /// <param name="smooth">
    /// Smooth far-terrain triangles: a triangle is two records drawn as three vertices, so a record is 1.5 vertices
    /// (the shader finds the triangle as gl_VertexID / 3). Block faces are one record drawn as six vertices.
    /// </param>
    internal void Add(MeshPageAllocator.Allocation allocation, int slot, bool smooth = false)
    {
        foreach (var run in allocation.Runs)
        {
            var batch = _batches[run.SlabId];
            if (batch.Commands.Count == 0) _visible.Add(batch);
            uint first = checked((uint)run.FirstPage * (uint)pageFaces);
            uint count = checked((uint)run.UsedFaces);
            Faces += count;
            batch.Commands.Add(smooth
                ? new(count / 2 * 3, 1, first / 2 * 3, checked((uint)slot))
                : new(checked(count * 6), 1, checked(first * 6), checked((uint)slot)));
        }
    }

    /// <summary>
    /// Adds the block faces of the direction groups in <paramref name="visible"/> (see <see cref="FaceGroups.VisibleMask"/>).
    /// Groups that follow each other in storage share a command.
    /// </summary>
    /// <param name="end">Records after the groups up to here (skirts) are always added.</param>
    internal void Add(MeshPageAllocator.Allocation allocation, int slot, FaceGroups groups, int visible, bool smooth = false, int end = -1)
    {
        int group = 0;
        while (group < FaceGroups.Count)
        {
            if ((visible & (1 << group)) == 0) { group++; continue; }
            int start = groups.Start(group);
            // Continue over the next group when it is visible, or empty and so free to cross.
            while (group < FaceGroups.Count && ((visible & (1 << group)) != 0 || groups.Start(group) == groups.Start(group + 1))) group++;
            AddRange(allocation, slot, start, groups.Start(group), smooth);
        }
        if (end > groups.Start(FaceGroups.Count)) AddRange(allocation, slot, groups.Start(FaceGroups.Count), end, smooth);
    }

    /// <summary>Adds the block faces [start, end) of a mesh, which may span several page runs.</summary>
    private void AddRange(MeshPageAllocator.Allocation allocation, int slot, int start, int end, bool smooth)
    {
        if (start == end) return;
        int runStart = 0;
        foreach (var run in allocation.Runs)
        {
            int from = Math.Max(start, runStart), to = Math.Min(end, runStart + run.UsedFaces);
            if (from < to)
            {
                var batch = _batches[run.SlabId];
                if (batch.Commands.Count == 0) _visible.Add(batch);
                uint first = checked((uint)(run.FirstPage * pageFaces + from - runStart)), count = (uint)(to - from);
                Faces += count;
                batch.Commands.Add(smooth
                    ? new(count / 2 * 3, 1, first / 2 * 3, checked((uint)slot))
                    : new(checked(count * 6), 1, checked(first * 6), checked((uint)slot)));
            }
            runStart += run.UsedFaces;
            if (runStart >= end) break;
        }
    }
}
