using System.Numerics;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics.Vulkan;

/// <summary>How new colors mix with what is there.</summary>
public enum Blend
{
    None,
    /// <summary>By the new color's alpha.</summary>
    Alpha,
    /// <summary>Added on top: things that glow.</summary>
    Add,
    /// <summary>Added on top, weighted by the new color's alpha.</summary>
    AddAlpha,
    /// <summary>By alpha, with colors already multiplied by it: the user interface.</summary>
    Premultiplied
}

/// <summary>Which side of triangles is left out; counterclockwise ones face the viewer.</summary>
public enum Cull { None, Back, Front }

/// <summary>One input of a vertex shader; <paramref name="Location"/> is its <c>layout(location)</c>.</summary>
public readonly record struct VertexAttribute(uint Location, Format Format, uint Offset);

/// <summary>What a vertex buffer holds. Compared by reference: keep one instance per layout.</summary>
public sealed class VertexLayout(uint stride, params VertexAttribute[] attributes)
{
    public uint Stride { get; } = stride;
    public VertexAttribute[] Attributes { get; } = attributes;
}

/// <summary>
/// Everything about a draw that is fixed in a Vulkan pipeline beside its shader. Each draw names its state in full, so
/// no pass has to restore anything for the next one.
/// </summary>
public readonly record struct DrawState
{
    public Blend Blend { get; init; }
    public Cull Cull { get; init; }
    /// <summary>Only draws what is nearer than the depth buffer says.</summary>
    public bool DepthTest { get; init; }
    public bool DepthWrite { get; init; }
    /// <summary>With <see cref="DepthTest"/>: only draws what is exactly as near as the depth buffer says.</summary>
    public bool DepthEqual { get; init; }
    /// <summary>Leaves the colors as they are.</summary>
    public bool DepthOnly { get; init; }
    public bool Wireframe { get; init; }
    public PrimitiveTopology Topology { get; init; }
    public VertexLayout? Vertices { get; init; }

    /// <summary>Solid things in the world: nearest wins, back faces left out.</summary>
    public static readonly DrawState World = new() { Cull = Cull.Back, DepthTest = true, DepthWrite = true, Topology = PrimitiveTopology.TriangleList };
    /// <summary>Solid things seen from both sides.</summary>
    public static readonly DrawState TwoSided = World with { Cull = Cull.None };
    /// <summary>Over or behind everything, without touching depth.</summary>
    public static readonly DrawState Overlay = new() { Topology = PrimitiveTopology.TriangleList };
}

/// <summary>
/// Reversed depth for everything drawn: the near plane maps to depth 1 and the far plane to 0 (cleared to 0, nearer
/// wins with "greater"). Float depth is densest near 0, which then lies far away, where the perspective divide spreads
/// depth thinnest, so the two cancel out and distant shores do not flicker.
/// </summary>
public static class DepthConvention
{
    /// <summary>
    /// Turns a projection whose depth runs from 0 (near) to w (far), as <c>Matrix4x4.CreatePerspectiveFieldOfView</c>
    /// makes them, into one from w to 0: z' = w - z. Clip x, y and w and so the frustum planes stay the same.
    /// </summary>
    public static Matrix4x4 Reverse(Matrix4x4 projection) =>
        projection * new Matrix4x4(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, -1, 0, 0, 0, 1, 1);
}
