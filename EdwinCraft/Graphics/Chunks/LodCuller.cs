using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// Keeps the resident chunks in a node array on the GPU, lets <c>lod.comp</c> choose the LOD nodes to show and
/// <c>cull.comp</c> write the draw commands. The CPU only writes the entries whose mesh changed, so a frame in which
/// nothing streams costs it no work per chunk. Nodes the view is missing come back as requests (<see cref="Requests"/>).
/// With occlusion culling a frame has two passes (see <c>cull.comp</c>), each with its own command buffer.
/// Graphics thread only.
/// </summary>
internal sealed unsafe class LodCuller : IDisposable
{
    // Must match LodNode in cull.comp and shader.vert. All zero is a free entry.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Node { public uint KeyXZ, KeyYL, RunStart, RunCount, Starts12, Starts34, Starts56, Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct Run { public uint Slab, First, Count, Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Totals { public uint Nodes, Commands, Faces, Reserved; }

    // Must match Request in lod.comp.
    [StructLayout(LayoutKind.Sequential)]
    internal struct Request { public uint KeyXZ, KeyYL; public float Priority; public uint Reserved; }

    internal const uint SmoothBit = 1u << 24, GroupedBit = 1u << 25, UniformBit = 1u << 26, SkirtsBit = 1u << 27, FarFacesBit = 1u << 28, ModelsBit = 1u << 29, OccupiedBit = 1u << 31, ChildrenBit = 1u << 20;
    private const int NodeBytes = 32, RunBytes = 16, TotalsBytes = 16, RequestBytes = 16, DrawBytes = 16, WorkGroup = 64;
    /// <summary>Requests one frame can report; more come back in later frames.</summary>
    internal const int MaxRequests = 2048;
    // Read back: the counters of both passes, then the request count and the requests.
    private const int ResultBytes = 2 * TotalsBytes + RequestBytes + MaxRequests * RequestBytes;

    // The drawn list of lod.comp: dispatch size and count, then two words per node. Bit 14 of the second is OVER_NEAR.
    private const int DrawnHead = 4 * sizeof(uint), DrawnBytes = 2 * sizeof(uint);
    private const uint SkirtsNeeded = 1u << 31, OverNear = 1u << 14;

    /// <summary>Which nodes a run of the shader draws; the values match cull.comp.</summary>
    internal enum Pass { All = 0, LastVisible = 1, NewlyVisible = 2 }

    /// <summary>A far chunk the last frame drew, and the octants its children covered (bit order as in <see cref="LodTree.Children"/>).</summary>
    internal readonly record struct DrawnNode(ChunkCoord Coord, byte Hidden);

    /// <summary>What the occlusion test needs: the culling camera's relative view-projection and the size of the target.</summary>
    internal readonly record struct Target(Matrix4x4 ViewProjection, uint Width, uint Height);

    private readonly Gpu _gpu;
    private readonly ChunkMeshFactory _meshes;
    private readonly Shader _program, _walk;
    // Those below exist from the first Sync on. The cells follow the render distance, the others the number of chunks.
    private GpuBuffer _cellBuffer = null!, _nodeBuffer = null!, _hiddenBuffer = null!, _visibleBuffer = null!, _refinedBuffer = null!, _drawnBuffer = null!;
    // lod.comp reads one level's nodes from one queue and appends their children to the other.
    private readonly GpuBuffer[] _queues = new GpuBuffer[2];
    private GpuBuffer _runBuffer;
    private readonly GpuBuffer _requestBuffer;
    /// <summary>What a frame wrote for the processor, one for every frame in flight.</summary>
    private sealed class Results(GpuBuffer numbers)
    {
        public GpuBuffer Numbers { get; } = numbers;
        /// <summary>The start of the drawn list, read back while someone wants it.</summary>
        public GpuBuffer? Drawn;
        public int DrawnRead;
        /// <summary>The frame that wrote it; 0 when it has been read.</summary>
        public long Frame;
    }
    private readonly Results[] _results = new Results[Gpu.FramesInFlight];
    private uint _drawnSum;
    private int _drawnMost;
    private bool _drawnCut;
    // The frame that wrote the list last read, and the last one with other chunks behind some indices.
    private long _drawnFrame, _nodesFrame;
    private readonly List<DrawnNode> _drawn = new();
    // Per pass, so the second pass never writes commands the first pass's draws still read.
    private readonly GpuBuffer?[] _commandBuffers = new GpuBuffer?[2];
    private readonly GpuBuffer[] _countBuffers = new GpuBuffer[2];
    private readonly DepthPyramid? _pyramid;
    private readonly ObjectOcclusion? _objects;

    private LodNodeSlots? _slots;
    private LodTree? _tree;
    private readonly List<LodRequest> _requests = new();
    private Node[] _nodes = [];
    private Run[] _runs = new Run[4096];
    private readonly RangeAllocator _runRanges = new();
    private readonly List<ChunkCoord> _changes = new();
    // GPU slab index -> slab ID; freed indices are reused, so the command buffer stays as small as the live slabs.
    private readonly List<int?> _slabs = new();
    private readonly Dictionary<int, int> _slabIndex = new();
    /// <summary>Per slab the runs in it, which limit its draw commands.</summary>
    private readonly List<int> _slabRuns = new();
    private int _commandSlabs, _commandsPerSlab;
    /// <summary>What the draw commands take.</summary>
    internal ulong CommandBytes => 2 * (ulong)_commandSlabs * (ulong)_commandsPerSlab * DrawBytes;
    // What Sync changed, written in one go at its end: every node once, runs by their first index.
    private readonly HashSet<int> _changedNodes = new(), _changedCells = new();
    private readonly Dictionary<int, int> _changedRuns = new();
    private readonly List<BufferCopy> _copies = new();
    // Entries without a chunk, until no list of drawn nodes that is still to be read may name them.
    private readonly Queue<(int Index, long Frame)> _resting = new();

    /// <summary>Draw commands, face records and chunks of the last finished frame.</summary>
    internal int FrameCommands { get; private set; }
    internal long FrameFaces { get; private set; }
    internal int FrameChunks { get; private set; }
    /// <summary>
    /// Occlusion culling for what is drawn after the terrain, against the terrain <see cref="Render"/> drew first; null
    /// when that frame had no depth pyramid.
    /// </summary>
    internal ObjectOcclusion? Objects { get; private set; }
    /// <summary>Chunks the last <see cref="Sync"/> brought up to date.</summary>
    internal IReadOnlyList<ChunkCoord> Changes => _changes;
    /// <summary>Nodes missing in the last finished frame.</summary>
    internal ReadOnlySpan<LodRequest> Requests => CollectionsMarshal.AsSpan(_requests);
    /// <summary>Whether <see cref="Drawn"/> is kept up to date.</summary>
    internal bool WantsDrawn { get; set; }
    /// <summary>
    /// Far chunks the last finished frame drew. Those that shared their ground with LOD0 chunks, as happens while a world
    /// loads, are left out.
    /// </summary>
    internal ReadOnlySpan<DrawnNode> Drawn => CollectionsMarshal.AsSpan(_drawn);
    /// <summary>Counts up when <see cref="Drawn"/> changes.</summary>
    internal long DrawnVersion { get; private set; }
    /// <summary>Frames whose requests arrived; stands still while nothing new is known.</summary>
    internal long ResultFrames { get; private set; }

    internal LodCuller(Gpu gpu, ChunkMeshFactory meshes)
    {
        _gpu = gpu;
        _meshes = meshes;
        _program = new Shader(gpu, Shader.PathOf("cull.comp"));
        _walk = new Shader(gpu, Shader.PathOf("lod.comp"));
        _requestBuffer = new(gpu, (MaxRequests + 1) * RequestBytes);
        for (int i = 0; i < _results.Length; i++) _results[i] = new(GpuBuffer.ForReading(gpu, ResultBytes));
        _runBuffer = new(gpu, (ulong)_runs.Length * RunBytes);
        // The totals are read back before the first slab exists, too.
        for (int i = 0; i < 2; i++) _countBuffers[i] = new(gpu, TotalsBytes);
        if (!string.Equals(Environment.GetEnvironmentVariable("EDWINCRAFT_OCCLUSION_CULLING"), "off", StringComparison.OrdinalIgnoreCase))
            (_pyramid, _objects) = (new(gpu), new(gpu));
    }

    /// <summary>Replaces a buffer by an empty one of another size.</summary>
    private GpuBuffer Zeroed(GpuBuffer? old, int bytes)
    {
        old?.Dispose();
        var buffer = new GpuBuffer(_gpu, (ulong)bytes);
        _gpu.Fill(buffer);
        return buffer;
    }

    /// <summary>Replaces a buffer by one of another size with the same contents; what is new is empty.</summary>
    private GpuBuffer Resized(GpuBuffer? old, int bytes)
    {
        var buffer = Zeroed(null, bytes);
        if (old == null) return buffer;
        ulong kept = Math.Min(old.Size, buffer.Size);
        _gpu.Copy(old.Slice(0, kept), buffer.Slice(0, kept));
        old.Dispose();
        return buffer;
    }

    // Must match cull.comp.
    internal const int ModelEndBits = 21, DetailStep = 512, DetailSteps = 2047;

    /// <summary>From how far on chunks leave out the details of block models, in blocks.</summary>
    internal float ModelDetailDistance { get; set; } = 16;

    internal static uint PackXZ(ChunkCoord coord) => (ushort)coord.X | ((uint)(ushort)coord.Z << 16);
    internal static uint PackYL(ChunkCoord coord) => (ushort)coord.Y | ((uint)coord.LodLevel << 16) | OccupiedBit;

    internal static Node NodeFor(ChunkCoord coord, int runStart, int runCount, MeshFormat format, FaceGroups groups, bool uniform = false, int skirtStart = -1, int modelCount = 0, int modelDetailCount = 0)
    {
        var node = new Node { KeyXZ = PackXZ(coord), KeyYL = PackYL(coord), RunStart = (uint)runStart, RunCount = (uint)runCount };
        // Reserved: the first skirt record; cull.comp leaves the skirts out unless lod.comp says a finer level is near.
        if (skirtStart >= 0) { node.KeyYL |= SkirtsBit; node.Reserved = (uint)skirtStart; }
        if (format == MeshFormat.Smooth) node.KeyYL |= SmoothBit;
        if (format == MeshFormat.FarFaces) node.KeyYL |= FarFacesBit;
        if (uniform) node.KeyYL |= UniformBit;
        if (groups.IsGrouped)
        {
            node.KeyYL |= GroupedBit;
            node.Starts12 = (uint)(groups.Start(1) | groups.Start(2) << 16);
            node.Starts34 = (uint)(groups.Start(3) | groups.Start(4) << 16);
            node.Starts56 = (uint)groups.Start(5) | (uint)groups.Start(6) << 16;
            if (modelCount > 0)
            {
                // Reserved: where the quads of block models end, which follow the groups, and how many of them are details, in
                // whole steps: the few left over are drawn everywhere.
                node.KeyYL |= ModelsBit;
                node.Reserved = checked((uint)(groups.Start(6) + modelCount)) | (uint)Math.Min(modelDetailCount / DetailStep, DetailSteps) << ModelEndBits;
                if (groups.Start(6) + modelCount >= 1 << ModelEndBits) throw new ArgumentOutOfRangeException(nameof(modelCount));
            }
        }
        return node;
    }

    /// <summary>
    /// Brings the node array up to date with the resident meshes. Call after this frame's uploads and before retired meshes are disposed: an entry never outlives the pages it points to.
    /// </summary>
    internal void Sync(ChunkProvider provider, LodTree tree, ChunkCoord player)
    {
        var grid = tree.Grid;
        _tree = tree;
        _changes.Clear();
        provider.TakeResidentChanges(_changes);
        var loaded = provider.LoadedChunks;
        if (_slots is null || !_slots.Grid.Equals(grid))
        {
            // Another render distance: every entry moves.
            _slots = new(grid);
            _nodes = [];
            _runRanges.Clear();
            CollectionsMarshal.AsSpan(_slabRuns).Clear();
            _changes.Clear();
            _changes.AddRange(loaded.Keys);
            _changedRuns.Clear();
            _resting.Clear();
            _cellBuffer = Zeroed(_cellBuffer, grid.Count * sizeof(uint));
        }
        while (_resting.TryPeek(out var rested) && rested.Frame + Gpu.FramesInFlight < _gpu.Frame) _slots.Free(_resting.Dequeue().Index);
        if (_slots.Waiting > 0) _slots.TakeWaiting(_changes);
        foreach (var coord in _changes)
        {
            if (loaded.TryGetValue(coord, out var mesh))
            {
                if (!_slots.Publish(coord, player, out int index)) continue;
                if (index >= _nodes.Length) Array.Resize(ref _nodes, Math.Max(4096, _nodes.Length * 3 / 2));
                if (_nodes[index].KeyYL == 0) _changedCells.Add(grid.IndexOf(coord));
                WriteNode(index, coord, mesh.GpuMesh as ChunkMesh, mesh.SourceChunkData?.IsUniform == true);
            }
            else if (_slots.Remove(coord, out int index))
            {
                ClearNode(index);
                _changedCells.Add(grid.IndexOf(coord));
                _resting.Enqueue((index, _gpu.Frame));
            }
        }
        WriteChanges();
    }

    private void WriteChanges()
    {
        int entries = Math.Max(1, _nodes.Length);
        if (_nodeBuffer is null || _nodeBuffer.Size != (ulong)entries * NodeBytes)
        {
            _nodeBuffer = Resized(_nodeBuffer, entries * NodeBytes);
            _hiddenBuffer = Resized(_hiddenBuffer, entries * sizeof(uint));
            _visibleBuffer = Resized(_visibleBuffer, entries * sizeof(uint));
            _refinedBuffer = Resized(_refinedBuffer, entries * sizeof(uint));
            // Written anew every frame, with every node once at most.
            _drawnBuffer = Zeroed(_drawnBuffer, DrawnHead + entries * DrawnBytes);
            for (int i = 0; i < 2; i++) _queues[i] = Zeroed(_queues[i], (4 + entries) * sizeof(uint));
        }
        if ((ulong)_runs.Length * RunBytes > _runBuffer.Size)
        {
            _runBuffer.Dispose();
            _runBuffer = GpuBuffer.From<Run>(_gpu, _runs);
        }
        else Write<Run>(_runBuffer, _runs, _changedRuns);
        Write<Node>(_nodeBuffer, _nodes, _changedNodes.Select(index => KeyValuePair.Create(index, 1)));
        Write(_cellBuffer, _slots!.Cells, _changedCells.Select(index => KeyValuePair.Create(index, 1)));
        if (_changedNodes.Count > 0) _nodesFrame = _gpu.Frame;
        _changedRuns.Clear();
        _changedNodes.Clear();
        _changedCells.Clear();
    }

    /// <summary>Copies ranges (first index, count) of a table that do not overlap.</summary>
    private void Write<T>(GpuBuffer buffer, ReadOnlySpan<T> table, IEnumerable<KeyValuePair<int, int>> ranges) where T : unmanaged
    {
        var data = new List<T>();
        _copies.Clear();
        foreach (var (first, count) in ranges)
        {
            _copies.Add(new((ulong)(data.Count * sizeof(T)), (ulong)(first * sizeof(T)), (ulong)(count * sizeof(T))));
            data.AddRange(table.Slice(first, count));
        }
        if (data.Count == 0) return;
        var staged = _gpu.Upload<T>(CollectionsMarshal.AsSpan(data));
        foreach (ref var copy in CollectionsMarshal.AsSpan(_copies)) copy.SrcOffset += staged.Offset;
        _gpu.Copy(staged.Buffer, buffer.Handle, CollectionsMarshal.AsSpan(_copies));
    }

    private void WriteNode(int index, ChunkCoord coord, ChunkMesh? mesh, bool uniform)
    {
        FreeRuns(_nodes[index]);
        if (mesh is null) _nodes[index] = NodeFor(coord, 0, 0, MeshFormat.Faces, default, uniform);
        else
        {
            var source = mesh.Allocation.Runs;
            int start = _runRanges.Allocate(source.Length);
            if (_runRanges.End > _runs.Length) Array.Resize(ref _runs, Math.Max(_runRanges.End, _runs.Length * 2));
            for (int i = 0; i < source.Length; i++)
            {
                _runs[start + i] = new()
                {
                    Slab = (uint)SlabIndex(source[i].SlabId),
                    First = checked((uint)(source[i].FirstPage * _meshes.Allocator.FacesPerPage)),
                    Count = (uint)source[i].UsedFaces
                };
                _slabRuns[(int)_runs[start + i].Slab]++;
            }
            // A freed range is only used again for the same number of runs, so ranges never overlap in part.
            _changedRuns[start] = source.Length;
            _nodes[index] = NodeFor(coord, start, source.Length, mesh.Format, mesh.Groups, skirtStart: mesh.SkirtStart, modelCount: mesh.ModelCount, modelDetailCount: mesh.ModelDetailCount);
        }
        _changedNodes.Add(index);
    }

    private void ClearNode(int index)
    {
        FreeRuns(_nodes[index]);
        _nodes[index] = default;
        _changedNodes.Add(index);
    }

    private void FreeRuns(in Node node)
    {
        if (node.RunCount == 0) return;
        foreach (var run in _runs.AsSpan((int)node.RunStart, (int)node.RunCount)) _slabRuns[(int)run.Slab]--;
        _runRanges.Free((int)node.RunStart, (int)node.RunCount);
    }

    private int SlabIndex(int slabId)
    {
        if (_slabIndex.TryGetValue(slabId, out int index)) return index;
        index = _slabs.IndexOf(null);
        if (index < 0) { index = _slabs.Count; _slabs.Add(slabId); _slabRuns.Add(0); }
        else _slabs[index] = slabId;
        _slabIndex.Add(slabId, index);
        return index;
    }

    /// <summary>Forgets a retired slab. Only empty slabs retire, so no entry points to it.</summary>
    internal void RemoveSlab(int slabId)
    {
        if (_slabIndex.Remove(slabId, out int index)) _slabs[index] = null;
    }

    /// <summary>
    /// Culls and draws the terrain with <paramref name="terrain"/> for <paramref name="camera"/>, the player's also while
    /// the debug camera is on. Without a <paramref name="target"/> (the debug camera looks from elsewhere, so its depth
    /// says nothing about the player's view) nothing is culled by occlusion.
    /// </summary>
    internal void Render(in Frustum frustum, Vector3 camera, bool cullDirections, Target? target, Shader terrain, in DrawState state)
    {
        ReadResults();
        Objects = null;
        if (_slots is null || _tree is null) return;
        // Also before the first mesh exists: the walk is what asks for it.
        Walk(frustum, camera);
        if (_slabs.Count == 0)
        {
            foreach (var counts in _countBuffers) _gpu.Fill(counts);
            RequestResults();
            return;
        }
        int commands = _slabRuns.Max() * MeshSlabBudget.CommandsPerRun;
        if (_commandSlabs < _slabs.Count || _commandsPerSlab < commands)
        {
            // Some more than now, so that a world that loads does not need others all the time.
            _commandSlabs = Math.Max(_commandSlabs, _slabs.Count + _slabs.Count / 4);
            _commandsPerSlab = Math.Max(_commandsPerSlab, commands + commands / 4);
            for (int i = 0; i < 2; i++)
            {
                _commandBuffers[i]?.Dispose();
                _commandBuffers[i] = new(_gpu, CommandBytes / 2);
                _countBuffers[i].Dispose();
                _countBuffers[i] = new(_gpu, (ulong)(TotalsBytes + _commandSlabs * sizeof(uint)));
            }
        }
        SetView(_program, frustum, camera);
        _program.SetUniform("uNearCount", _slots.Grid.Levels[0].Count);
        _program.SetUniform("uCommandsPerSlab", _commandsPerSlab);
        _program.SetUniform("uCullDirections", cullDirections);
        _program.SetUniform("uModelDetailDistance", ModelDetailDistance);
        // The first pass does not look at the pyramid, but Vulkan wants every texture of a shader set.
        _program.SetTexture("uDepthPyramid", _gpu.Target.Depth!);
        if (target is not { } view || _pyramid is null)
        {
            Cull(Pass.All, 0);
            _gpu.Fill(_countBuffers[1]);
            Draw(0, terrain, state);
        }
        else
        {
            SetOcclusionUniforms(_program, view);
            Cull(Pass.LastVisible, 0);
            Draw(0, terrain, state);
            using (_gpu.Measure("Depth pyramid")) _pyramid.Build();
            Objects = _objects;
            _objects!.Begin(_pyramid, view);
            _pyramid.SetOn(_program);
            Cull(Pass.NewlyVisible, 1);
            Draw(1, terrain, state);
        }
        RequestResults();
    }

    /// <summary>The uniforms of <c>occlusion.glsl</c>.</summary>
    internal static void SetOcclusionUniforms(Shader program, in Target view)
    {
        // Row 0 of the depth buffer is the top of the picture, where y is 1: turned over, y counts rows like the shader does.
        program.SetUniform("uViewProjection", view.ViewProjection * Matrix4x4.CreateScale(1, -1, 1));
        program.SetUniform("uViewport", new Vector2(view.Width, view.Height));
    }

    private static void SetView(Shader program, in Frustum frustum, Vector3 camera)
    {
        Span<Vector4> planes = stackalloc Vector4[6];
        frustum.RelativeTo(camera, planes);
        program.SetUniform("uPlanes", planes);
        var origin = CameraOrigin.From(camera);
        program.SetUniform("uCameraBlock", origin.X, origin.Y, origin.Z);
        program.SetUniform("uCameraFraction", origin.Fraction);
        program.SetUniform("uWrapPeriod", (float)WorldWrap.PeriodBlocks);
        program.SetUniform("uWrapCenter", new Vector2(camera.X, camera.Z));
    }

    /// <summary>Runs lod.comp: fills the drawn list, the hidden octants and the requests.</summary>
    private void Walk(in Frustum frustum, Vector3 camera)
    {
        ClearQueue(_drawnBuffer);
        _gpu.Fill(_requestBuffer.Slice(0, RequestBytes));
        var tree = _tree!;
        if (tree.Top == 0) return;
        using var part = _gpu.Measure("Choose LOD");

        SetView(_walk, frustum, camera);
        SetLevels(_walk, tree.Grid);
        _walk.SetUniform("uRefine", tree.RefineDistances);
        _walk.SetUniform("uTop", tree.Top);
        _walk.SetUniform("uRootRadius", tree.RootRadius);
        var (first, width) = tree.RootRange;
        _walk.SetUniform("uRootRange", first, width);
        _walk.SetUniform("uViewDistance", tree.ViewDistance);
        _walk.SetUniform("uHysteresis", LodTree.Hysteresis);
        _walk.SetBuffer(0, _cellBuffer);
        _walk.SetBuffer(1, _nodeBuffer);
        _walk.SetBuffer(2, _hiddenBuffer);
        _walk.SetBuffer(5, _drawnBuffer);
        _walk.SetBuffer(6, _refinedBuffer);
        _walk.SetBuffer(7, _requestBuffer);

        int queue = 0;
        ClearQueue(_queues[queue]);
        _walk.SetBuffer(3, _queues[1 - queue]);
        _walk.SetBuffer(4, _queues[queue]);
        _walk.SetUniform("uRoots", true);
        _gpu.Dispatch(_walk, (uint)(width * (2 * tree.RootRadius + 1) * width + WorkGroup - 1) / WorkGroup);
        _walk.SetUniform("uRoots", false);
        for (int level = tree.Top; level >= 1; level--)
        {
            ClearQueue(_queues[1 - queue]);
            _walk.SetBuffer(3, _queues[queue]);
            _walk.SetBuffer(4, _queues[1 - queue]);
            _gpu.DispatchIndirect(_walk, _queues[queue]);
            queue = 1 - queue;
        }
    }

    /// <summary>The uniform of <c>lod_nodes.glsl</c>.</summary>
    private static void SetLevels(Shader program, LodGrid grid)
    {
        Span<int> levels = stackalloc int[grid.Levels.Length * 4];
        for (int i = 0; i < grid.Levels.Length; i++)
        {
            var level = grid.Levels[i];
            (levels[i * 4], levels[i * 4 + 1], levels[i * 4 + 2], levels[i * 4 + 3]) = (level.Base, level.SizeX, level.SizeY, level.SizeZ);
        }
        program.SetUniform4("uLevels", levels);
    }

    // An empty queue: no groups (x 0, y 1, z 1) and no items.
    private static void ClearQueue(GpuBuffer buffer) => buffer.Write<uint>([0, 1, 1, 0]);

    private void Cull(Pass pass, int set)
    {
        using var part = _gpu.Measure(pass == Pass.NewlyVisible ? "Cull newly visible" : "Cull");
        _gpu.Fill(_countBuffers[set]);
        _program.SetUniform("uPass", (int)pass);
        _program.SetBuffer(0, _cellBuffer);
        _program.SetBuffer(1, _nodeBuffer);
        _program.SetBuffer(2, _drawnBuffer);
        _program.SetBuffer(3, _runBuffer);
        _program.SetBuffer(4, _commandBuffers[set]!);
        _program.SetBuffer(5, _countBuffers[set]);
        _program.SetBuffer(6, _visibleBuffer);
        _program.SetUniform("uFar", false);
        _gpu.Dispatch(_program, (uint)(_slots!.Grid.Levels[0].Count + WorkGroup - 1) / WorkGroup);
        _program.SetUniform("uFar", true);
        _gpu.DispatchIndirect(_program, _drawnBuffer);
    }

    private void Draw(int set, Shader terrain, in DrawState state)
    {
        using var part = _gpu.Measure(set == 0 ? "Draw" : "Draw newly visible");
        terrain.SetBuffer(1, _nodeBuffer);
        terrain.SetBuffer(2, _hiddenBuffer);
        terrain.SetBuffer(3, _cellBuffer);
        SetLevels(terrain, _slots!.Grid);
        for (int i = 0; i < _slabs.Count; i++)
        {
            if (_slabs[i] is not { } slabId) continue;
            terrain.SetBuffer(0, _meshes.FaceBuffer(slabId));
            _gpu.DrawIndirectCount(terrain, state, _commandBuffers[set]!.Slice((ulong)i * (ulong)_commandsPerSlab * DrawBytes, (ulong)_commandsPerSlab * DrawBytes),
                _countBuffers[set].Slice((ulong)(TotalsBytes + i * sizeof(uint)), sizeof(uint)), _commandsPerSlab);
        }
    }

    // The results are read without waiting, once the card is done with the frame.
    private void RequestResults()
    {
        var results = _results[_gpu.Frame % _results.Length];
        for (int set = 0; set < 2; set++) _gpu.Copy(_countBuffers[set].Slice(0, TotalsBytes), results.Numbers.Slice((ulong)set * TotalsBytes, TotalsBytes));
        _gpu.Copy(_requestBuffer, results.Numbers.Slice(2 * TotalsBytes, _requestBuffer.Size));
        results.Frame = _gpu.Frame;
        results.DrawnRead = 0;
        if (!WantsDrawn) return;
        // Room for more than the last time; a list that outgrows it is read again.
        results.DrawnRead = Math.Min(_drawnMost * 2 + 4096, (int)(_drawnBuffer.Size - DrawnHead) / DrawnBytes);
        ulong size = (ulong)(DrawnHead + results.DrawnRead * DrawnBytes);
        if (results.Drawn == null || results.Drawn.Size < size)
        {
            results.Drawn?.Dispose();
            results.Drawn = GpuBuffer.ForReading(_gpu, size * 2);
        }
        _gpu.Copy(_drawnBuffer.Slice(0, size), results.Drawn);
    }

    private void ReadResults()
    {
        // The frame that used this frame's buffers before; the card is done with it, as this one has begun.
        var results = _results[_gpu.Frame % _results.Length];
        if (results.Frame == 0 || _gpu.FinishedFrame < results.Frame) return;
        var totals = results.Numbers.Read<Totals>(2);
        (FrameChunks, FrameCommands, FrameFaces) = ((int)(totals[0].Nodes + totals[1].Nodes), (int)(totals[0].Commands + totals[1].Commands), (long)totals[0].Faces + totals[1].Faces);
        var head = results.Numbers.Read<uint>(2, 2 * TotalsBytes);
        int count = (int)Math.Min(head[0], MaxRequests);
        _requests.Clear();
        foreach (ref readonly var request in results.Numbers.Read<Request>(count, 2 * TotalsBytes + RequestBytes)) _requests.Add(Unpack(request));
        if (results.DrawnRead > 0 && (head[1] != _drawnSum || _drawnCut || _drawnFrame < _nodesFrame)) ReadDrawn(results, head[1]);
        results.Frame = 0;
        ResultFrames++;
    }

    private void ReadDrawn(Results results, uint sum)
    {
        int all = (int)results.Drawn!.Read<uint>(4)[3], count = Math.Min(all, results.DrawnRead);
        _drawnMost = all;
        // A list that was cut off is read again, and so is one from before the nodes changed.
        (_drawnSum, _drawnCut, _drawnFrame) = (sum, count < all, results.Frame);
        DrawnVersion++;
        _drawn.Clear();
        var items = results.Drawn.Read<uint>(count * 2, DrawnHead);
        for (int i = 0; i < items.Length; i += 2)
        {
            uint index = items[i] & ~SkirtsNeeded, hidden = items[i + 1];
            // The entry may have been cleared since.
            if ((hidden & OverNear) == 0 && index < _nodes.Length && _nodes[index] is { KeyYL: >= OccupiedBit } node)
                _drawn.Add(new(CoordOf(node.KeyXZ, node.KeyYL), (byte)hidden));
        }
    }

    internal static LodRequest Unpack(in Request request) =>
        new(CoordOf(request.KeyXZ, request.KeyYL), (request.KeyYL & ChildrenBit) != 0, request.Priority);

    private static ChunkCoord CoordOf(uint keyXZ, uint keyYL) => new((short)keyXZ, (short)keyYL, (short)(keyXZ >> 16), (byte)((keyYL >> 16) & 15));

    public void Dispose()
    {
        GpuBuffer?[] buffers = [_cellBuffer, _nodeBuffer, _hiddenBuffer, _visibleBuffer, _refinedBuffer, _drawnBuffer, _runBuffer, _requestBuffer, .. _results.SelectMany(r => new[] { r.Numbers, r.Drawn }), .. _queues, .. _commandBuffers, .. _countBuffers];
        foreach (var buffer in buffers) buffer?.Dispose();
        _program.Dispose();
        _walk.Dispose();
        _pyramid?.Dispose();
        _objects?.Dispose();
    }
}
