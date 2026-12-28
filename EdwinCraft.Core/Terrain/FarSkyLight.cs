using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Terrain;

/// <summary>
/// The light of the sky far from the player, in large cells: it goes on where the <see cref="LightGrid"/> ends, so that a
/// place under rock is as dark from afar as from close by. Made of the <see cref="SolidParts"/> that far chunks keep.
/// </summary>
public sealed class FarSkyLight(byte level) : ILightCube
{
    private readonly SkyLight _sky = new((ChunkData.ChunkSize << level) / SolidParts.Count);

    public byte Level => level;
    public int Chunks => SkyLight.Size / SolidParts.Count;
    public ChunkCoord Corner { get; private set; }
    /// <summary>Four times the light by cell, so up to 240, x first, then y, then z.</summary>
    public byte[] Cells { get; } = new byte[SkyLight.Size * SkyLight.Size * SkyLight.Size];

    public void Compute(ChunkCoord corner, Func<ChunkCoord, ChunkData?> chunk, BlockRegistry blocks)
    {
        const int parts = SolidParts.Count;
        Corner = corner;
        _sky.Clear();
        int above = SkyLight.Range / (ChunkData.ChunkSize << level);
        for (int cz = 0; cz < Chunks; cz++)
        for (int cx = 0; cx < Chunks; cx++)
        for (int cy = Chunks - 1 + above; cy >= 0; cy--)
        {
            var solid = SolidParts.Find(new ChunkCoord(corner.X + cx, corner.Y + cy, corner.Z + cz, level), chunk);
            for (int z = 0; z < parts; z++)
            for (int x = 0; x < parts; x++)
            for (int y = parts - 1; y >= 0; y--)
                _sky.Add(cx * parts + x, cy * parts + y, cz * parts + z, !solid[x, y, z]);
        }
        _sky.Spread();
        _sky.LightSurfaces();
        for (int i = 0; i < Cells.Length; i++) Cells[i] = (byte)(_sky.Levels[i] * 4);
    }
}
