using EdwinCraft.Core.Terrain.Chunks;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Chunks;

internal sealed class GlChunkMesh(GL gl) : IChunkGpuMesh
{
    private readonly GL _gl = gl;
    private uint _vao;
    private uint _ssbo;
    private nuint _capacity;

    public ulong AllocatedBytes => (ulong)_capacity;
    public bool CanReuse => _vao != 0 && _ssbo != 0;

    internal void Create(ReadOnlySpan<uint> faces)
    {
        _vao = _gl.GenVertexArray();
        _ssbo = _gl.GenBuffer();
        Update(faces);
    }

    internal unsafe void Update(ReadOnlySpan<uint> faces)
    {
        nuint needed = (nuint)faces.Length * sizeof(uint);
        _gl.BindBuffer(BufferTargetARB.ShaderStorageBuffer, _ssbo);
        fixed (uint* data = faces)
        {
            // Preserve capacity reuse and shrink oversized buffers on their next upload.
            if (needed > _capacity || (_capacity > needed * 2 && _capacity > 100_000))
            {
                _gl.BufferData(BufferTargetARB.ShaderStorageBuffer, needed, data, BufferUsageARB.DynamicDraw);
                _capacity = needed;
            }
            else
                _gl.BufferSubData(BufferTargetARB.ShaderStorageBuffer, 0, needed, data);
        }
    }

    internal void Render(ShaderManager shaderManager, System.Numerics.Matrix4x4 model, uint faceCount)
    {
        if (_vao == 0 || faceCount == 0) return;
        shaderManager.SetModelMatrix(model);
        _gl.BindVertexArray(_vao);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _ssbo);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, checked(faceCount * 6));
    }

    public void Dispose()
    {
        _gl.DeleteVertexArray(_vao);
        _gl.DeleteBuffer(_ssbo);
        _vao = _ssbo = 0;
        _capacity = 0;
    }
}
