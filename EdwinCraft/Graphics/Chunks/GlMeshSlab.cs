using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class GlMeshSlab : IDisposable
{
    private readonly GL _gl;
    private readonly uint _faces, _indirect;

    internal unsafe GlMeshSlab(GL gl, int bytes, int pages)
    {
        _gl = gl;
        _faces = gl.GenBuffer(); _indirect = gl.GenBuffer();
        gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _faces);
        gl.BufferData(BufferTargetARB.ShaderStorageBuffer, (nuint)bytes, null, BufferUsageARB.DynamicDraw);
        gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _indirect);
        gl.BufferData(BufferTargetARB.DrawIndirectBuffer, (nuint)(pages * Core.Terrain.Chunks.MeshSlabBudget.CommandBytesPerPage), null, BufferUsageARB.StreamDraw);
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
        _gl.BindBuffer(BufferTargetARB.DrawIndirectBuffer, _indirect);
        fixed (MeshDrawCommand* data = commands)
            _gl.BufferSubData(BufferTargetARB.DrawIndirectBuffer, 0, (nuint)(commands.Length * 16), data);
        _gl.MultiDrawArraysIndirect(PrimitiveType.Triangles, null, (uint)commands.Length, 0);
    }

    public void Dispose() { _gl.DeleteBuffer(_faces); _gl.DeleteBuffer(_indirect); }
}
