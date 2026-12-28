using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// Light in the cells of a cube of chunks around the player. One computation takes some ten milliseconds, so it belongs on
/// a worker; one thread at a time.
/// </summary>
public interface ILightCube
{
    /// <summary>LOD level of the chunks that make up the cube.</summary>
    byte Level { get; }
    /// <summary>Such chunks per axis.</summary>
    int Chunks { get; }
    /// <summary>The chunk with the lowest coordinates.</summary>
    ChunkCoord Corner { get; }

    /// <param name="chunk">The loaded chunks of all levels.</param>
    void Compute(ChunkCoord corner, Func<ChunkCoord, ChunkData?> chunk, BlockRegistry blocks);
}

public static class LightCubes
{
    /// <summary>Edge length in blocks.</summary>
    public static int Blocks(this ILightCube cube) => cube.Chunks * (ChunkData.ChunkSize << cube.Level);

    /// <summary>The corner of the cube whose middle is nearest to a place: at most half a chunk away on each axis.</summary>
    public static ChunkCoord CornerAround(this ILightCube cube, Vector3 place)
    {
        return new(Along(place.X), Along(place.Y), Along(place.Z), cube.Level);
        int Along(float at) => (int)MathF.Floor(at / (ChunkData.ChunkSize << cube.Level) + 0.5f) - cube.Chunks / 2;
    }
}
