using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Graphics.Chunks;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>
/// Box around an object, relative to the culling camera. <paramref name="DepthPull"/> is the share of its distance the
/// object's depth is drawn nearer than it is (see <c>fartree.vert</c>). Must match Box in <c>occlusion.comp</c>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly record struct OcclusionBox(Vector3 Low, float DepthPull, Vector3 High, float Reserved)
{
    public static OcclusionBox Around(Vector3 center, Vector3 half, float depthPull = 0) => new(center - half, depthPull, center + half, 0);
}

/// <summary>OpenGL's command for glDrawArraysIndirect.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DrawArraysIndirectCommand { public uint Count, InstanceCount, First, BaseInstance; }

/// <summary>OpenGL's command for glDrawElementsIndirect.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DrawElementsIndirectCommand { public uint Count, InstanceCount, FirstIndex; public int BaseVertex; public uint BaseInstance; }

/// <summary>
/// Occlusion culling for what is drawn after the terrain (trees, far plants, characters): the GPU tests a box per
/// indirect draw command against the depth pyramid of this frame's terrain and empties the commands of hidden ones.
/// A pass gets it as <see cref="Passes.FrameContext.Occlusion"/>, null in frames without a pyramid. Main thread only.
/// </summary>
public sealed unsafe class ObjectOcclusion : IDisposable
{
    private const int WorkGroup = 64;
    private readonly GL _gl;
    private readonly Shader _program;
    private readonly uint _boxes;
    private GlDepthPyramid? _pyramid;
    private GlLodCuller.Target _target;

    internal ObjectOcclusion(GL gl)
    {
        _gl = gl;
        _program = new Shader(gl, Path.Combine(AppContext.BaseDirectory, "Graphics", "Shader", "occlusion.comp"));
        _boxes = gl.CreateBuffer();
    }

    /// <summary>The pyramid and view the frame's tests use.</summary>
    internal void Begin(GlDepthPyramid pyramid, in GlLodCuller.Target target) => (_pyramid, _target) = (pyramid, target);

    /// <summary>
    /// Gives <paramref name="program"/>, a compute shader of its own that includes <c>occlusion.glsl</c>, this frame's pyramid and
    /// view. The program must be current. False when there is no pyramid; the program must then skip the test.
    /// </summary>
    internal bool Prepare(Shader program)
    {
        if (_pyramid is null) return false;
        GlLodCuller.SetOcclusionUniforms(program, _target);
        _pyramid.Bind();
        return true;
    }

    /// <summary>
    /// Sets the instance count to 0 in every command of <paramref name="commands"/> whose box is hidden; box i belongs to
    /// command i, <paramref name="commandWords"/> 32-bit words each. Changes the current program and storage buffers 0
    /// and 1, so call it before setting up the draw.
    /// </summary>
    internal void Cull(uint commands, int commandWords, ReadOnlySpan<OcclusionBox> boxes)
    {
        if (boxes.IsEmpty) return;
        fixed (OcclusionBox* p = boxes) _gl.NamedBufferData(_boxes, (nuint)(boxes.Length * sizeof(OcclusionBox)), p, GLEnum.StreamDraw);
        _program.Use();
        if (!Prepare(_program)) return;
        _program.SetUniform("uCount", boxes.Length);
        _program.SetUniform("uCommandWords", commandWords);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 0, _boxes);
        _gl.BindBufferBase(BufferTargetARB.ShaderStorageBuffer, 1, commands);
        _gl.DispatchCompute((uint)(boxes.Length + WorkGroup - 1) / WorkGroup, 1, 1);
        _gl.MemoryBarrier(MemoryBarrierMask.CommandBarrierBit);
    }

    public void Dispose()
    {
        _gl.DeleteBuffer(_boxes);
        _program.Dispose();
    }
}
