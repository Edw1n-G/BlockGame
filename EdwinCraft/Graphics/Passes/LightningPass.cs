using System.Numerics;
using EdwinCraft.Core.Common;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics.Passes;

/// <summary>A lightning bolt as a jagged, glowing ribbon with one side branch; terrain in front hides it.</summary>
public sealed class LightningPass : IRenderPass
{
    private const int Points = 34, BranchPoints = 9, VerticesPerSegment = 6;
    /// <summary>Width of the glow at a distance of one block; the bolt looks equally wide at every distance.</summary>
    private const float AngularWidth = 0.02f;

    private readonly GL _gl;
    private readonly Shader _shader;
    private readonly uint _vao, _vbo;
    private readonly Vector4[] _vertices = new Vector4[(Points - 1 + BranchPoints - 1) * VerticesPerSegment];

    public unsafe LightningPass(GL gl)
    {
        _gl = gl;
        string dir = Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader");
        _shader = new Shader(gl, Path.Combine(dir, "lightning.vert"), Path.Combine(dir, "lightning.frag"));
        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(_vertices.Length * sizeof(Vector4)), null, BufferUsageARB.StreamDraw);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 4, VertexAttribPointerType.Float, false, (uint)sizeof(Vector4), (void*)0);
        gl.BindVertexArray(0);
    }

    public int Order => PassOrder.Lightning;
    /// <summary>0 (no bolt) to 1.</summary>
    public float Brightness { get; set; }
    public Vector3 Top { get; set; }
    public Vector3 Bottom { get; set; }
    /// <summary>Shape of the bolt.</summary>
    public long Seed { get; set; }

    public unsafe void Draw(in FrameContext frame)
    {
        if (Brightness <= 0 || frame.CameraInWater) return;
        Span<Vector3> main = stackalloc Vector3[Points], branch = stackalloc Vector3[BranchPoints];
        Storm.Bolt(frame.Origin.Relative(Top), frame.Origin.Relative(Bottom), Seed, main);
        // The branch leaves in the upper half and ends beside the bolt.
        var fork = main[Points / 3];
        var down = main[^1] - main[0];
        var aside = Vector3.Cross(Vector3.Normalize(fork), Vector3.UnitY) * down.Length() * (Seed % 2 == 0 ? 0.22f : -0.22f);
        Storm.Bolt(fork, fork + down * 0.35f + aside, Seed + 1, branch);
        int count = Ribbon(main, 1, 0);
        count = Ribbon(branch, 0.5f, count);

        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);
        _gl.DepthMask(false);
        _gl.Disable(EnableCap.CullFace);
        _shader.Use();
        _shader.SetUniform("uView", frame.View);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uBrightness", Brightness);
        _gl.BindVertexArray(_vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        fixed (Vector4* data = _vertices)
            _gl.BufferSubData(BufferTargetARB.ArrayBuffer, 0, (nuint)(count * sizeof(Vector4)), data);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)count);
        _gl.BindVertexArray(0);
        _gl.Enable(EnableCap.CullFace);
        _gl.DepthMask(true);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        _gl.Disable(EnableCap.Blend);
    }

    // Two triangles per segment, turned to the camera; it thins out towards the end. The sides at a joint are shared, so
    // the ribbon has no gaps.
    private int Ribbon(ReadOnlySpan<Vector3> points, float width, int at)
    {
        Vector3 Side(ReadOnlySpan<Vector3> p, int i)
        {
            var along = p[Math.Min(i + 1, p.Length - 1)] - p[Math.Max(i - 1, 0)];
            float half = p[i].Length() * AngularWidth * 0.5f * width * (1 - 0.6f * i / (p.Length - 1));
            return Vector3.Normalize(Vector3.Cross(along, p[i])) * half;
        }
        for (int i = 0; i + 1 < points.Length; i++)
        {
            Vector3 a = points[i], b = points[i + 1], sa = Side(points, i), sb = Side(points, i + 1);
            Vector4 a0 = new(a - sa, -1), a1 = new(a + sa, 1), b0 = new(b - sb, -1), b1 = new(b + sb, 1);
            _vertices[at++] = a0; _vertices[at++] = a1; _vertices[at++] = b1;
            _vertices[at++] = a0; _vertices[at++] = b1; _vertices[at++] = b0;
        }
        return at;
    }

    public void Dispose()
    {
        _shader.Dispose();
        _gl.DeleteBuffer(_vbo);
        _gl.DeleteVertexArray(_vao);
    }
}
