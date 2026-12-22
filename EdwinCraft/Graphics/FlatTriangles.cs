using System.Numerics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>
/// Coloured triangles that are posed on the CPU every frame and drawn in one call with daylight and fog. For small
/// moving things of a few dozen triangles, where a skinned model or instancing would cost more than it saves.
/// </summary>
public sealed class FlatTriangles : IDisposable
{
    private const int FloatsPerVertex = 6;

    private static readonly DrawState State = DrawState.TwoSided with
    {
        Vertices = new(FloatsPerVertex * sizeof(float), new(0, Format.R32G32B32Sfloat, 0), new(1, Format.R32G32B32Sfloat, 12))
    };

    private readonly Gpu _gpu;
    private readonly Shader _shader;
    private readonly float[] _data;
    private int _length;

    public FlatTriangles(Gpu gpu, int maxVertices)
    {
        _gpu = gpu;
        _data = new float[maxVertices * FloatsPerVertex];
        _shader = new Shader(gpu, Shader.PathOf("flat_triangles.vert"), Shader.PathOf("flat_triangles.frag"));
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
    public void Draw(in FrameContext frame)
    {
        if (_length == 0) return;
        _shader.SetUniform("uView", frame.View);
        _shader.SetUniform("uProjection", frame.Projection);
        _shader.SetUniform("uDaylight", frame.Daylight);
        _shader.SetUniform("uFogColor", frame.FogColor);
        _shader.SetUniform("uFogStart", frame.FogStart);
        _shader.SetUniform("uFogEnd", frame.FogEnd);
        _gpu.Draw(_shader, State, _gpu.Upload<float>(_data.AsSpan(0, _length)), _length / FloatsPerVertex);
        _length = 0;
    }

    public void Dispose()
    {
        _shader.Dispose();
    }
}
