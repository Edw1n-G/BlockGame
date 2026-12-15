using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Meshing;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// Keeps the resident chunks in a flat node array on the GPU and lets <c>cull.comp</c> write the draw commands. The CPU
/// only writes the entries whose mesh changed, so a frame in which nothing streams costs it no work per chunk.
/// With occlusion culling a frame has two passes (see <c>cull.comp</c>), each with its own command buffer.
/// Graphics thread only.
/// </summary>
internal sealed unsafe class GlLodCuller : IDisposable
{
    // Must match LodNode in cull.comp and shader.vert. All zero is a free entry.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Node { public uint KeyXZ, KeyYL, RunStart, RunCount, Starts12, Starts34, Starts56, Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Run { public uint Slab, First, Count, Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Totals { public uint Nodes, Commands, Faces, Reserved; }

    internal const uint SmoothBit = 1u << 24, GroupedBit = 1u << 25, OccupiedBit = 1u << 31;
    private const int NodeBytes = 32, RunBytes = 16, TotalsBytes = 16, WorkGroup = 64, Readbacks = 4;

    /// <summary>Which nodes a run of the shader draws; the values match cull.comp.</summary>
    internal enum Pass { All = 0, LastVisible = 1, NewlyVisible = 2 }

    /// <summary>What the occlusion test needs: the culling camera's relative view-projection and the render target.</summary>
    internal readonly record struct Target(Matrix4x4 ViewProjection, uint Framebuffer, int Width, int Height, Vector2 SnapGrid);

    private readonly GL _gl;
    private readonly GlChunkMeshFactory _meshes;
    private readonly Shader _program;
    private readonly uint _vao, _nodeBuffer, _hiddenBuffer, _runBuffer, _visibleBuffer, _readback;
    // Per pass, so the second pass never writes commands the first pass's draws still read.
    private readonly uint[] _commandBuffers = new uint[2], _countBuffers = new uint[2];
    private readonly GlDepthPyramid? _pyramid;
    private readonly Totals* _totals;
    private readonly nint[] _fences = new nint[Readbacks];
    private int _nextReadback;

    private LodNodeSlots? _slots;
    private Node[] _nodes = [];
    private Run[] _runs = new Run[4096];
    private readonly RangeAllocator _runRanges = new();
    private readonly List<ChunkCoord> _changes = new();
    // GPU slab index -> slab ID; freed indices are reused, so the command buffer stays as small as the live slabs.
    private readonly List<int?> _slabs = new();
    private readonly Dictionary<int, int> _slabIndex = new();
    private int _commandSlabs;

    /// <summary>Draw commands, face records and chunks of the latest frame whose counters arrived (a few frames old).</summary>
    internal int FrameCommands { get; private set; }
    internal long FrameFaces { get; private set; }
    internal int FrameChunks { get; private set; }

    internal GlLodCuller(GL gl, GlChunkMeshFactory meshes)
    {
        _gl = gl;
        _meshes = meshes;
        _program = new Shader(gl, Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", "cull.comp"));
        _vao = gl.GenVertexArray();
        _nodeBuffer = gl.GenBuffer(); _hiddenBuffer = gl.GenBuffer(); _runBuffer = gl.GenBuffer();
        _visibleBuffer = gl.GenBuffer(); _readback = gl.GenBuffer();
        for (int i = 0; i < 2; i++) { _commandBuffers[i] = gl.GenBuffer(); _countBuffers[i] = gl.GenBuffer(); }
        if (!string.Equals(Environment.GetEnvironmentVariable("EDWINCRAFT_OCCLUSION_CULLING"), "off", StringComparison.OrdinalIgnoreCase))
            _pyramid = new(gl);
        Reallocate(_runBuffer, _runs);
        gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, _readback);
        gl.BufferStorage(BufferStorageTarget.CopyWriteBuffer, 2 * Readbacks * TotalsBytes, null,
            BufferStorageMask.MapReadBit | BufferStorageMask.MapPersistentBit | BufferStorageMask.MapCoherentBit);
        _totals = (Totals*)gl.MapBufferRange(BufferTargetARB.CopyWriteBuffer, 0, 2 * Readbacks * TotalsBytes,
            MapBufferAccessMask.ReadBit | MapBufferAccessMask.PersistentBit | MapBufferAccessMask.CoherentBit);
    }

    private void Reallocate<T>(uint buffer, T[] data) where T : unmanaged
    {
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, buffer);
        fixed (T* source = data)
            _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)(data.Length * sizeof(T)), source, BufferUsageARB.DynamicDraw);
    }

    internal static uint PackXZ(ChunkCoord coord) => (ushort)coord.X | ((uint)(ushort)coord.Z << 16);
    internal static uint PackYL(ChunkCoord coord) => (ushort)coord.Y | ((uint)coord.LodLevel << 16) | OccupiedBit;

    internal static Node NodeFor(ChunkCoord coord, int runStart, int runCount, bool smooth, FaceGroups groups)
    {
        var node = new Node { KeyXZ = PackXZ(coord), KeyYL = PackYL(coord), RunStart = (uint)runStart, RunCount = (uint)runCount };
        if (smooth) node.KeyYL |= SmoothBit;
        if (groups.IsGrouped)
        {
            node.KeyYL |= GroupedBit;
            node.Starts12 = (uint)(groups.Start(1) | groups.Start(2) << 16);
            node.Starts34 = (uint)(groups.Start(3) | groups.Start(4) << 16);
            node.Starts56 = (uint)groups.Start(5) | (uint)groups.Start(6) << 16;
        }
        return node;
    }

    /// <summary>
    /// Brings the node array up to date with the resident meshes. Call after this frame's uploads, before they are
    /// fenced, and before retired meshes are disposed: an entry never outlives the pages it points to.
    /// </summary>
    internal void Sync(ChunkProvider provider, LodGrid grid, ChunkCoord player)
    {
        _changes.Clear();
        provider.TakeResidentChanges(_changes);
        var loaded = provider.LoadedChunks;
        if (_slots is null || !_slots.Grid.Equals(grid))
        {
            // Another render distance: every entry moves.
            _slots = new(grid);
            _nodes = new Node[grid.Count];
            _runRanges.Clear();
            _changes.Clear();
            _changes.AddRange(loaded.Keys);
            Reallocate(_nodeBuffer, _nodes);
            _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _hiddenBuffer);
            _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)(grid.Count * sizeof(uint)), null, BufferUsageARB.DynamicCopy);
            Reallocate(_visibleBuffer, new uint[grid.Count]);
        }
        if (_slots.Waiting > 0) _slots.TakeWaiting(_changes);
        foreach (var coord in _changes)
        {
            if (loaded.TryGetValue(coord, out var mesh))
            {
                if (_slots.Publish(coord, player, out int index)) WriteNode(index, coord, mesh.GpuMesh as GlChunkMesh);
            }
            else if (_slots.Remove(coord, out int index)) ClearNode(index);
        }
    }

    private void WriteNode(int index, ChunkCoord coord, GlChunkMesh? mesh)
    {
        FreeRuns(_nodes[index]);
        if (mesh is null) _nodes[index] = NodeFor(coord, 0, 0, smooth: false, default);
        else
        {
            var source = mesh.Allocation.Runs;
            int start = _runRanges.Allocate(source.Length);
            if (_runRanges.End > _runs.Length)
            {
                Array.Resize(ref _runs, Math.Max(_runRanges.End, _runs.Length * 2));
                Reallocate(_runBuffer, _runs);
            }
            for (int i = 0; i < source.Length; i++)
                _runs[start + i] = new()
                {
                    Slab = (uint)SlabIndex(source[i].SlabId),
                    First = checked((uint)(source[i].FirstPage * _meshes.Allocator.FacesPerPage)),
                    Count = (uint)source[i].UsedFaces
                };
            _meshes.Write<Run>(_runBuffer, start * RunBytes, _runs.AsSpan(start, source.Length));
            _nodes[index] = NodeFor(coord, start, source.Length, mesh.Smooth, mesh.Groups);
        }
        _meshes.Write<Node>(_nodeBuffer, index * NodeBytes, _nodes.AsSpan(index, 1));
    }

    private void ClearNode(int index)
    {
        FreeRuns(_nodes[index]);
        _nodes[index] = default;
        _meshes.Write<Node>(_nodeBuffer, index * NodeBytes, _nodes.AsSpan(index, 1));
    }

    private void FreeRuns(in Node node)
    {
        if (node.RunCount != 0) _runRanges.Free((int)node.RunStart, (int)node.RunCount);
    }

    private int SlabIndex(int slabId)
    {
        if (_slabIndex.TryGetValue(slabId, out int index)) return index;
        index = _slabs.IndexOf(null);
        if (index < 0) { index = _slabs.Count; _slabs.Add(slabId); }
        else _slabs[index] = slabId;
        _slabIndex.Add(slabId, index);
        return index;
    }

    /// <summary>Forgets a retired slab. Only empty slabs retire, so no entry points to it.</summary>
    internal void RemoveSlab(int slabId)
    {
        if (_slabIndex.Remove(slabId, out int index)) _slabs[index] = null;
    }

    private int CommandsPerSlab => _meshes.Allocator.PagesPerSlab * MeshSlabBudget.CommandsPerPage;

    /// <summary>
    /// Culls and draws the terrain for <paramref name="camera"/>, the player's also while the debug camera is on.
    /// <paramref name="useTerrain"/> makes the terrain program current. Without a <paramref name="target"/> (the debug
    /// camera looks from elsewhere, so its depth says nothing about the player's view) nothing is culled by occlusion.
    /// </summary>
    internal void Render(in Frustum frustum, Vector3 camera, bool cullDirections, Target? target, Action useTerrain)
    {
        PollTotals();
        if (_slots is null || _slabs.Count == 0) return;
        if (_commandSlabs < _slabs.Count)
        {
            _commandSlabs = _slabs.Count;
            for (int i = 0; i < 2; i++)
            {
                _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _commandBuffers[i]);
                _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)((long)_commandSlabs * CommandsPerSlab * 16), null, BufferUsageARB.DynamicCopy);
                _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _countBuffers[i]);
                _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)(TotalsBytes + _commandSlabs * sizeof(uint)), null, BufferUsageARB.DynamicCopy);
            }
        }
        _program.Use();
        SetUniforms(frustum, camera, cullDirections, target);
        if (target is not { } view || _pyramid is null or { Failed: true })
        {
            Cull(Pass.All, 0);
            ClearCounts(1);
            useTerrain();
            Draw(0);
        }
        else
        {
            Cull(Pass.LastVisible, 0);
            useTerrain();
            Draw(0);
            bool occlusion = _pyramid.Build(view.Framebuffer, view.Width, view.Height);
            _program.Use();
            // Without depth this frame draws everything, the first pass's chunks twice; later frames skip occlusion.
            Cull(occlusion ? Pass.NewlyVisible : Pass.All, 1);
            useTerrain();
            Draw(1);
        }
        RequestTotals();
    }

    private void SetUniforms(in Frustum frustum, Vector3 camera, bool cullDirections, Target? target)
    {
        var grid = _slots!.Grid;
        Span<int> levels = stackalloc int[grid.Levels.Length * 4];
        for (int i = 0; i < grid.Levels.Length; i++)
        {
            var level = grid.Levels[i];
            (levels[i * 4], levels[i * 4 + 1], levels[i * 4 + 2], levels[i * 4 + 3]) = (level.Base, level.SizeX, level.SizeY, level.SizeZ);
        }
        _program.SetUniform("uNodeCount", grid.Count);
        _program.SetUniform4("uLevels", levels);
        _program.SetUniform("uCommandsPerSlab", CommandsPerSlab);
        Span<Vector4> planes = stackalloc Vector4[6];
        frustum.RelativeTo(camera, planes);
        _program.SetUniform("uPlanes", planes);
        var origin = CameraOrigin.From(camera);
        _program.SetUniform("uCameraBlock", origin.X, origin.Y, origin.Z);
        _program.SetUniform("uCameraFraction", origin.Fraction);
        _program.SetUniform("uWrapPeriod", (float)WorldWrap.PeriodBlocks);
        _program.SetUniform("uWrapCenter", new Vector2(camera.X, camera.Z));
        _program.SetUniform("uCullDirections", cullDirections);
        if (target is not { } view) return;
        _program.SetUniform("uViewProjection", view.ViewProjection);
        _program.SetUniform("uViewport", new Vector2(view.Width, view.Height));
        // Snapping moves a vertex by at most half a cell.
        _program.SetUniform("uSnapMargin", view.SnapGrid.X > 0 ? new Vector2(0.5f / view.SnapGrid.X, 0.5f / view.SnapGrid.Y) : Vector2.Zero);
    }

    private void ClearCounts(int set)
    {
        uint zero = 0;
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _countBuffers[set]);
        _gl.ClearBufferData(GLEnum.ShaderStorageBuffer, GLEnum.R32ui, GLEnum.RedInteger, GLEnum.UnsignedInt, &zero);
    }

    private void Cull(Pass pass, int set)
    {
        ClearCounts(set);
        _program.SetUniform("uPass", (int)pass);
        BindNodes();
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 3, _runBuffer);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 4, _commandBuffers[set]);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 5, _countBuffers[set]);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 6, _visibleBuffer);
        _gl.DispatchCompute((uint)(_slots!.Grid.Count + WorkGroup - 1) / WorkGroup, 1, 1);
        _gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.ShaderStorageBarrierBit | MemoryBarrierMask.BufferUpdateBarrierBit);
    }

    private void BindNodes()
    {
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, _nodeBuffer);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 2, _hiddenBuffer);
    }

    private void Draw(int set)
    {
        _gl.BindVertexArray(_vao);
        BindNodes();
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _commandBuffers[set]);
        _gl.BindBuffer(BufferTargetARB.ParameterBuffer, _countBuffers[set]);
        for (int i = 0; i < _slabs.Count; i++)
        {
            if (_slabs[i] is not { } slabId) continue;
            _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _meshes.FaceBuffer(slabId));
            _gl.MultiDrawArraysIndirectCount(PrimitiveType.Triangles, (void*)((long)i * CommandsPerSlab * 16),
                TotalsBytes + i * sizeof(uint), (uint)CommandsPerSlab, 0);
        }
    }

    // The counters are read without waiting: the GPU copies them into mapped memory and a fence tells when they arrived.
    private void RequestTotals()
    {
        if (_fences[_nextReadback] != 0) return;
        _gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, _readback);
        for (int set = 0; set < 2; set++)
        {
            _gl.BindBuffer(BufferTargetARB.CopyReadBuffer, _countBuffers[set]);
            _gl.CopyBufferSubData(CopyBufferSubDataTarget.CopyReadBuffer, CopyBufferSubDataTarget.CopyWriteBuffer, 0,
                (2 * _nextReadback + set) * TotalsBytes, TotalsBytes);
        }
        _fences[_nextReadback] = _gl.FenceSync(SyncCondition.SyncGpuCommandsComplete, SyncBehaviorFlags.None);
        _nextReadback = (_nextReadback + 1) % Readbacks;
    }

    private void PollTotals()
    {
        // Oldest first, so the newest arrived result stays.
        for (int i = 0; i < Readbacks; i++)
        {
            int slot = (_nextReadback + i) % Readbacks;
            if (_fences[slot] == 0) continue;
            if (_gl.ClientWaitSync(_fences[slot], (SyncObjectMask)0, 0) is not (GLEnum.AlreadySignaled or GLEnum.ConditionSatisfied)) return;
            _gl.DeleteSync(_fences[slot]);
            _fences[slot] = 0;
            Totals first = _totals[2 * slot], second = _totals[2 * slot + 1];
            (FrameChunks, FrameCommands, FrameFaces) = ((int)(first.Nodes + second.Nodes), (int)(first.Commands + second.Commands), (long)first.Faces + second.Faces);
        }
    }

    public void Dispose()
    {
        foreach (nint fence in _fences) if (fence != 0) _gl.DeleteSync(fence);
        _gl.BindBuffer(BufferTargetARB.CopyWriteBuffer, _readback);
        _gl.UnmapBuffer(BufferTargetARB.CopyWriteBuffer);
        foreach (uint buffer in (uint[])[_nodeBuffer, _hiddenBuffer, _runBuffer, _visibleBuffer, _readback, .. _commandBuffers, .. _countBuffers]) _gl.DeleteBuffer(buffer);
        _gl.DeleteVertexArray(_vao);
        _program.Dispose();
        _pyramid?.Dispose();
    }
}
