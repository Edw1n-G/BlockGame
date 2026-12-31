using System.Numerics;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Core.Terrain.Chunks;

/// <summary>Uploads completed CPU mesh data on the main thread.</summary>
public interface IChunkGpuMeshFactory
{
    IChunkGpuMesh Create(in MeshUpload mesh);
}

/// <summary>What the words of a chunk's mesh are. Two of them are a record, the unit of <see cref="SkirtStart"/> and <see cref="ShadowStart"/>.</summary>
public enum MeshFormat
{
    /// <summary>Block faces with light, a record each.</summary>
    Faces,
    /// <summary>Block faces of far terrain, a word each: they are all lit the same.</summary>
    FarFaces,
    /// <summary>Quads of smooth far terrain, two records each (see <see cref="SurfaceNets"/>).</summary>
    Smooth
}

/// <summary>A finished mesh for <see cref="IChunkGpuMeshFactory.Create"/>, valid only during the call.</summary>
public readonly ref struct MeshUpload
{
    /// <summary>The whole mesh, an even number.</summary>
    public required ReadOnlySpan<uint> Words { get; init; }
    /// <summary>From the chunk's cells to the world.</summary>
    public required Matrix4x4 Model { get; init; }
    public MeshFormat Format { get; init; }
    /// <summary>
    /// Direction groups, which a renderer may skip when they face away; default: ungrouped. They count faces with
    /// <see cref="MeshFormat.FarFaces"/> and otherwise records.
    /// </summary>
    public FaceGroups Groups { get; init; }
    /// <summary>First record of the skirts, which follow the groups and can be left out where no finer level is near; -1 for none.</summary>
    public int SkirtStart { get; init; }
    /// <summary>Records right after the groups that are quads of block models: they may face any way, so they are always drawn.</summary>
    public int ModelCount { get; init; }
    /// <summary>How many of them, the first ones, can be left out far away.</summary>
    public int ModelDetailCount { get; init; }
    /// <summary>The blocks that are models, which cast shadows by themselves (see <c>BlockModels.PackPlaced</c>); null without any.</summary>
    public uint[]? ModelBlocks { get; init; }
    /// <summary>First record of the quads that cast shadows (see <see cref="ShadowQuads"/>). They come last and are not drawn.</summary>
    public int ShadowStart { get; init; }
    /// <summary>How many there are, a word each.</summary>
    public int ShadowCount { get; init; }
}
