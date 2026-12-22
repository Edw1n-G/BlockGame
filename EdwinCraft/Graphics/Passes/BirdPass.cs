using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Passes;

/// <summary>
/// Draws <see cref="BirdFlocks"/> as flat-shaded low-poly birds. The triangles are posed on the CPU and drawn in one
/// call: with at most <see cref="BirdFlocks.MaxBirds"/> birds that is cheaper than culling them one by one.
/// </summary>
public sealed class BirdPass : IRenderPass
{
    private const int FloatsPerVertex = 6;
    private const int MaxVertices = BirdFlocks.MaxBirds * BirdShape.Vertices;

    private readonly GL _gl;
    private readonly BirdFlocks _flocks;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly float[] _data = new float[MaxVertices * FloatsPerVertex];

    public int Order => PassOrder.Birds;

    public unsafe BirdPass(GL gl, BirdFlocks flocks)
    {
        _gl = gl;
        _flocks = flocks;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "bird.vert"), Path.Combine(dir, "bird.frag"));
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

    public unsafe void Draw(in FrameContext frame)
    {
        var birds = _flocks.Birds;
        if (birds.IsEmpty || frame.CameraInWater) return;
        int length = 0;
        Span<Vector3> corners = stackalloc Vector3[BirdShape.Vertices];
        Span<Vector3> colors = stackalloc Vector3[BirdShape.Vertices];
        foreach (ref readonly var bird in birds)
        {
            if (bird.Scale <= 0) continue;
            BirdShape.Pose(bird, corners, colors);
            var position = frame.Origin.Relative(bird.Position);
            for (int i = 0; i < corners.Length; i++)
            {
                (position + corners[i]).CopyTo(_data, length);
                colors[i].CopyTo(_data, length + 3);
                length += FloatsPerVertex;
            }
        }
        if (length == 0) return;
        bool cull = _gl.IsEnabled(EnableCap.CullFace);
        _gl.Disable(EnableCap.CullFace); // Wings are single sheets seen from both sides.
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
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(length * sizeof(float)), data);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(length / FloatsPerVertex));
        _gl.BindVertexArray(0);
        if (cull) _gl.Enable(EnableCap.CullFace);
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
