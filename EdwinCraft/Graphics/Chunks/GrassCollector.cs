using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

/// <summary>
/// Lists the visible grass block tops near the camera on the GPU (<c>grass_collect.comp</c>). The CPU only picks the
/// chunks and hands over where their top faces lie; the block list and its count never come back.
/// Graphics thread only.
/// </summary>
internal sealed unsafe class GrassCollector : IDisposable
{
    /// <summary>One work group: chunk origin, then first record (24 bits) and record count - 1 (see the shader).</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct Job(int X, int Y, int Z, uint Records);

    internal const int JobRecords = 64;
    /// <summary>Most grass blocks each of the two lists can hold.</summary>
    internal const int Capacity = 1 << 16;

    private readonly GL _gl;
    private readonly GlChunkMeshFactory _meshes;
    private readonly Shader _program;
    private readonly uint _jobBuffer;
    private readonly Dictionary<int, List<Job>> _jobs = new();

    /// <summary>The listed blocks (ivec4 each, see the shader): near ones from 0, far ones from <see cref="Capacity"/>.</summary>
    internal uint Blocks { get; }
    /// <summary>Two indirect draws (near, then far) with one instance per listed block; <c>baseInstance</c> is the list's start.</summary>
    internal uint DrawArguments { get; }

    internal GrassCollector(GL gl, GlChunkMeshFactory meshes)
    {
        _gl = gl;
        _meshes = meshes;
        _program = new Shader(gl, Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", "grass_collect.comp"));
        _jobBuffer = gl.GenBuffer();
        Blocks = gl.GenBuffer();
        DrawArguments = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, Blocks);
        gl.BufferData(BufferTargetARB.ShaderStorageBuffer, 2 * Capacity * 16, null, BufferUsageARB.DynamicCopy);
        gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, DrawArguments);
        gl.BufferData(BufferTargetARB.ShaderStorageBuffer, 32, null, BufferUsageARB.DynamicCopy);
    }

    /// <summary>
    /// Adds the jobs for the first <paramref name="topFaces"/> records of a mesh. Top faces are its first group
    /// (<see cref="FaceGroups.StorageOrder"/>), split over the runs of its allocation.
    /// </summary>
    internal static void AddJobs(ReadOnlySpan<MeshPageAllocator.Run> runs, int facesPerPage, int topFaces, int x, int y, int z, Dictionary<int, List<Job>> jobs)
    {
        foreach (var run in runs)
        {
            if (topFaces <= 0) return;
            int first = run.FirstPage * facesPerPage, count = Math.Min(topFaces, run.UsedFaces);
            topFaces -= count;
            if (!jobs.TryGetValue(run.SlabId, out var list)) jobs.Add(run.SlabId, list = new());
            for (int i = 0; i < count; i += JobRecords)
                list.Add(new(x, y, z, (uint)(first + i) | (uint)(Math.Min(JobRecords, count - i) - 1) << 24));
        }
    }

    /// <summary>
    /// Lists the grass within <paramref name="radius"/> blocks of the culling camera (the player's, also while the debug
    /// camera is on). Call after this frame's uploads and before retired meshes are disposed.
    /// </summary>
    /// <param name="margin">How far grass may reach out of its block top's center, so none is culled too early.</param>
    /// <param name="nearRadius">Blocks nearer than this go to the near list, the others to the far list.</param>
    /// <param name="nearVertices">Vertices per block of the near draw.</param>
    /// <param name="farVertices">Vertices per block of the far draw.</param>
    /// <param name="occlusion">Leaves out blocks whose grass this frame's terrain hides; null keeps them.</param>
    /// <returns>Whether there may be anything to draw.</returns>
    internal bool Collect(ChunkProvider provider, in Frustum frustum, Vector3 camera, int grassLayer, float radius, float nearRadius, float margin, uint nearVertices, uint farVertices,
        ObjectOcclusion? occlusion)
    {
        foreach (var list in _jobs.Values) list.Clear();
        Span<Vector4> planes = stackalloc Vector4[6];
        frustum.RelativeTo(camera, planes);
        const int size = ChunkData.ChunkSize;
        var origin = CameraOrigin.From(camera);
        int cx = origin.X >> 4, cy = origin.Y >> 4, cz = origin.Z >> 4, reach = (int)MathF.Ceiling(radius / size);
        var loaded = provider.LoadedChunks;
        for (int x = cx - reach; x <= cx + reach; x++)
        for (int z = cz - reach; z <= cz + reach; z++)
        for (int y = cy - reach; y <= cy + reach; y++)
        {
            // Plain camera-relative coordinates, so near the world border this is already the nearest copy.
            var center = origin.Relative(x * size, y * size, z * size, new Vector3(size / 2f));
            float outsideX = Math.Max(0, Math.Abs(center.X) - size / 2f), outsideZ = Math.Max(0, Math.Abs(center.Z) - size / 2f);
            if (outsideX * outsideX + outsideZ * outsideZ > radius * radius) continue;
            if (!IsVisible(planes, center, size / 2f, margin)) continue;
            if (!loaded.TryGetValue(new ChunkCoord(x, y, z, 0), out var chunk)) continue;
            if (chunk.GpuMesh is not GlChunkMesh { Smooth: false, Groups.IsGrouped: true } mesh) continue;
            AddJobs(mesh.Allocation.Runs, _meshes.Allocator.FacesPerPage, mesh.Groups.Start(1), x * size, y * size, z * size, _jobs);
        }

        int total = 0;
        foreach (var list in _jobs.Values) total += list.Count;
        if (total == 0) return false;
        uint* arguments = stackalloc uint[8] { nearVertices, 0, 0, 0, farVertices, 0, 0, Capacity };
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, DrawArguments);
        _gl.BufferSubData(BufferTargetARB.ShaderStorageBuffer, 0, 32, arguments);

        // Orphaned every frame, so it never waits for the previous frame's dispatch.
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _jobBuffer);
        _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)(total * sizeof(Job)), null, BufferUsageARB.StreamDraw);
        _program.Use();
        _program.SetUniform("uPlanes", planes);
        _program.SetUniform("uCameraBlock", origin.X, origin.Y, origin.Z);
        _program.SetUniform("uCameraFraction", origin.Fraction);
        _program.SetUniform("uGrassLayer", grassLayer);
        _program.SetUniform("uCapacity", Capacity);
        _program.SetUniform("uRadius", radius);
        _program.SetUniform("uNearRadius", nearRadius);
        _program.SetUniform("uMargin", margin);
        _program.SetUniform("uOcclusion", occlusion?.Prepare(_program) == true);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, _jobBuffer);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 2, Blocks);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 3, DrawArguments);
        int firstJob = 0;
        foreach (var (slab, list) in _jobs)
        {
            if (list.Count == 0) continue;
            _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _jobBuffer);
            fixed (Job* data = CollectionsMarshal.AsSpan(list))
                _gl.BufferSubData(BufferTargetARB.ShaderStorageBuffer, firstJob * sizeof(Job), (nuint)(list.Count * sizeof(Job)), data);
            _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _meshes.FaceBuffer(slab));
            _program.SetUniform("uFirstJob", firstJob);
            // The dispatches share only the atomic count, so they need no barrier between them.
            _gl.DispatchCompute((uint)list.Count, 1, 1);
            firstJob += list.Count;
        }
        _gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit | MemoryBarrierMask.ShaderStorageBarrierBit);
        return true;
    }

    /// <summary>Whether a camera-relative cube grown by <paramref name="margin"/> touches the frustum.</summary>
    internal static bool IsVisible(ReadOnlySpan<Vector4> planes, Vector3 center, float half, float margin)
    {
        foreach (var plane in planes)
        {
            var normal = new Vector3(plane.X, plane.Y, plane.Z);
            var size = Vector3.Abs(normal);
            if (Vector3.Dot(normal, center) + plane.W < -(size.X + size.Y + size.Z) * half - margin) return false;
        }
        return true;
    }

    public void Dispose()
    {
        _gl.DeleteBuffer(_jobBuffer);
        _gl.DeleteBuffer(Blocks);
        _gl.DeleteBuffer(DrawArguments);
        _program.Dispose();
    }
}
