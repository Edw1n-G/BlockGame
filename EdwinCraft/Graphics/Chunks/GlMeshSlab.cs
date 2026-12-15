using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class GlMeshSlab : IDisposable
{
    private readonly GL _gl;
    private readonly uint _faces;
    private readonly int _commandBytes;
    // Only the CPU command path fills it; GPU culling writes one command buffer shared by all slabs.
    private uint _indirect;

    internal unsafe GlMeshSlab(GL gl, int bytes, int pages)
    {
        _gl = gl;
        _faces = gl.GenBuffer();
        _commandBytes = pages * Core.Terrain.Chunks.MeshSlabBudget.CommandsPerPage * 16;
        gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _faces);
        gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)bytes, null, BufferUsageARB.DynamicDraw);
        var error = gl.GetError();
        if (error != GLEnum.NoError) { Dispose(); throw new InvalidOperationException($"Slab allocation failed: {error}"); }
    }

    internal uint FaceBuffer => _faces;

    internal unsafe void Upload(int byteOffset, ReadOnlySpan<uint> words)
    {
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _faces);
        fixed (uint* data = words)
            _gl.BufferSubData(BufferTargetARB.ShaderStorageBuffer, byteOffset, (nuint)(words.Length * 4), data);
    }

    internal unsafe void Draw(ReadOnlySpan<MeshDrawCommand> commands)
    {
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _faces);
        bool created = _indirect == 0;
        if (created) _indirect = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _indirect);
        if (created) _gl.BufferData(BufferTargetARB.DrawIndirectBuffer, (nuint)_commandBytes, null, BufferUsageARB.StreamDraw);
        fixed (MeshDrawCommand* data = commands)
            _gl.BufferSubData(BufferTargetARB.DrawIndirectBuffer, 0, (nuint)(commands.Length * 16), data);
        _gl.MultiDrawArraysIndirect(PrimitiveType.Triangles, null, (uint)commands.Length, 0);
    }

    public void Dispose() { _gl.DeleteBuffer(_faces); _gl.DeleteBuffer(_indirect); }
}
