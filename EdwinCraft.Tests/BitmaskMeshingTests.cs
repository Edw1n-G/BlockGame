using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

/// <summary>The experimental bitmask mesher must produce exactly the faces of <see cref="Lod0Mesher"/>, grouped by direction.</summary>
public class BitmaskMeshingTests : EngineTestBase
{
    [Theory]
    [InlineData(1, 0.0, false)]
    [InlineData(2, 0.5, false)]
    [InlineData(3, 0.85, false)]
    [InlineData(4, 0.5, true)]
    [InlineData(5, 0.3, true)]
    [InlineData(6, 1.0, false)]
    public void SameFacesAsLod0Mesher(int seed, double fill, bool mixed)
    {
        var random = new Random(seed);
        var registry = Session.BlockRegistry;
        ushort[] palette = mixed
            ? [Stone, registry.GetBlockId("core:glass"), registry.FluidId, registry.GetBlockId("core:lantern"), registry.GetBlockId("core:dirt")]
            : [Stone, registry.GetBlockId("core:dirt"), registry.GetBlockId("core:grass")];
        for (int i = 0; i < 27; i++)
        {
            var coord = new ChunkCoord(i / 9 - 1, i / 3 % 3 - 1, i % 3 - 1, 0);
            if (i != 13 && random.NextDouble() < 0.15) { AddChunk(coord); continue; } // some neighbors all air
            var blocks = new ushort[ChunkData.BlockCount];
            for (int b = 0; b < blocks.Length; b++)
            {
                // Terrain-like: denser at the bottom, with noise.
                int y = (b >> 4) & 15;
                double p = fill * (1.2 - y / 16.0) + (random.NextDouble() - 0.5) * 0.6;
                if (p > 0.5) blocks[b] = palette[random.Next(palette.Length)];
            }
            AddChunk(coord, blocks);
        }
        var center = Provider.Chunkdata[new ChunkCoord(0, 0, 0, 0)];
        using var reference = new Lod0Mesher(center.Coord, center, Provider, registry);
        using var bitmask = new BitmaskLod0Mesher(center.Coord, center, Provider, registry);

        Assert.Equal(Records(reference).OrderBy(r => r), Records(bitmask).OrderBy(r => r));
        // Every record sits in its direction's range.
        var records = Records(bitmask);
        for (int face = 0; face < 6; face++)
            for (int i = bitmask.DirectionStart[face]; i < bitmask.DirectionStart[face + 1]; i++)
                Assert.Equal(face, (int)((records[i] >> 12) & 7));
        Assert.Equal(records.Length, bitmask.DirectionStart[6]);
    }

    private static ulong[] Records(BaseMesher mesh)
    {
        var words = mesh.CpuFaces;
        var result = new ulong[words.Length / 2];
        for (int i = 0; i < result.Length; i++) result[i] = words[2 * i] | (ulong)words[2 * i + 1] << 32;
        return result;
    }
}
