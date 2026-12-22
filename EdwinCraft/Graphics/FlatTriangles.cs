using System.Numerics;
using EdwinCraft.Graphics.Passes;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Coloured triangles that are posed on the CPU every frame and drawn in one call with daylight and fog. For small
/// moving things of a few dozen triangles, where a skinned model or instancing would cost more than it saves.
/// </summary>
public sealed class FlatTriangles : IDisposable
{
    private const int FloatsPerVertex = 6;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly float[] _data;
    private int _length;

    public unsafe FlatTriangles(GL gl, int maxVertices)
    {
        _gl = gl;
        _data = new float[maxVertices * FloatsPerVertex];
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "flat_triangles.vert"), Path.Combine(dir, "flat_triangles.frag"));
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_data.Length * sizeof(float)), null, BufferUsageARB.StreamDraw);
        uint stride = FloatsPerVertex * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        gl.BindVertexArray(0);
    }

    /// <summary>Adds triangles, three corners each, around a position relative to the camera.</summary>
    public void Add(Vector3 position, ReadOnlySpan<Vector3> corners, ReadOnlySpan<Vector3> colors)
    {
        for (int i = 0; i < corners.Length; i++)
        {
            (position + corners[i]).CopyTo(_data, _length);
            colors[i].CopyTo(_data, _length + 3);
            _length += FloatsPerVertex;
        }
    }

    /// <summary>Draws everything added since the last call, from both sides.</summary>
    public unsafe void Draw(in FrameContext frame)
    {
        if (_length == 0) return;
        bool cull = _gl.IsEnabled(EnableCap.CullFace);
        _gl.Disable(EnableCap.CullFace);
        _shader.Use();
        _shader.SetUniform("uView", frame.View);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uDaylight", frame.Daylight);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (float* data = _data)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(_length * sizeof(float)), data);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(_length / FloatsPerVertex));
        _gl.BindVertexArray(0);
        if (cull) _gl.Enable(EnableCap.CullFace);
        _length = 0;
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
