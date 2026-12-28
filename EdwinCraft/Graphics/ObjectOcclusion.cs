using System.Numerics;
using System.Runtime.InteropServices;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Graphics.Vulkan;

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

/// <summary>
/// Occlusion culling for what is drawn after the terrain (trees, far plants, characters): the GPU tests a box per
/// indirect draw command against the depth pyramid of this frame's terrain and empties the commands of hidden ones.
/// A pass gets it as <see cref="Passes.FrameContext.Occlusion"/>, null in frames without a pyramid. Main thread only.
/// </summary>
public sealed class ObjectOcclusion : IDisposable
{
    private const int WorkGroup = 64;
    private readonly Gpu _gpu;
    private readonly Shader _program;
    private DepthPyramid? _pyramid;
    private LodCuller.Target _target;

    internal ObjectOcclusion(Gpu gpu)
    {
        _gpu = gpu;
        _program = new Shader(gpu, Shader.PathOf("occlusion.comp"));
    }

    /// <summary>The pyramid and view the frame's tests use.</summary>
    internal void Begin(DepthPyramid pyramid, in LodCuller.Target target) => (_pyramid, _target) = (pyramid, target);

    /// <summary>
    /// Gives <paramref name="program"/>, a compute shader of its own that includes <c>occlusion.glsl</c>, this frame's pyramid and
    /// view. False when there is no pyramid; the program must then skip the test.
    /// </summary>
    internal bool Prepare(Shader program)
    {
        if (_pyramid is null) return false;
        LodCuller.SetOcclusionUniforms(program, _target);
        _pyramid.SetOn(program);
        return true;
    }

    /// <summary>
    /// Sets the instance count to 0 in every command of <paramref name="commands"/> whose box is hidden; box i belongs to
    /// command i, <paramref name="commandWords"/> 32-bit words each. Interrupts drawing, so better called once
    /// before a group of draws than before each of them.
    /// </summary>
    internal void Cull(BufferSlice commands, int commandWords, ReadOnlySpan<OcclusionBox> boxes)
    {
        if (boxes.IsEmpty || !Prepare(_program)) return;
        _program.SetUniform("uCount", boxes.Length);
        _program.SetUniform("uCommandWords", commandWords);
        _program.SetBuffer(0, _gpu.Upload(boxes));
        _program.SetBuffer(1, commands);
        _gpu.Dispatch(_program, (uint)(boxes.Length + WorkGroup - 1) / WorkGroup);
    }

    public void Dispose() => _program.Dispose();
}
