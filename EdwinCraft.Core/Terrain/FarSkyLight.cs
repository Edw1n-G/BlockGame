using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Lod;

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

    // Guards what another worker may read in the meantime, see CopyAround.
    private readonly Lock _gate = new();
    private bool _known;

    public void Compute(ChunkCoord corner, Func<ChunkCoord, ChunkData?> chunk, BlockRegistry blocks)
    {
        const int parts = SolidParts.Count;
        bool known = false;
        _sky.Clear();
        int above = SkyLight.Range / (ChunkData.ChunkSize << level);
        for (int cz = 0; cz < Chunks; cz++)
        for (int cx = 0; cx < Chunks; cx++)
        for (int cy = Chunks - 1 + above; cy >= 0; cy--)
        {
            var found = SolidParts.Find(new ChunkCoord(corner.X + cx, corner.Y + cy, corner.Z + cz, level), chunk);
            known |= found is not null;
            var solid = found ?? default;
            for (int z = 0; z < parts; z++)
            for (int x = 0; x < parts; x++)
            for (int y = parts - 1; y >= 0; y--)
                _sky.Add(cx * parts + x, cy * parts + y, cz * parts + z, !solid[x, y, z]);
        }
        if (known) _sky.LightSides();
        _sky.Spread();
        _sky.LightSurfaces();
        lock (_gate)
        {
            (Corner, _known) = (corner, known);
            for (int i = 0; i < Cells.Length; i++) Cells[i] = (byte)(_sky.Levels[i] * 4);
        }
    }

    /// <summary>
    /// Copies the light in and one cell around a cube of <paramref name="count"/> - 2 cells per axis, up to
    /// <see cref="SkyLight.Full"/>. False when nothing is known there yet. Any thread.
    /// </summary>
    /// <param name="corner">The LOD0 chunk with the lowest coordinates of that cube.</param>
    public bool CopyAround(ChunkCoord corner, int count, Span<byte> cells)
    {
        lock (_gate)
        {
            int size = LodTree.Size(level) / SolidParts.Count, perChunk = ChunkData.ChunkSize / size;
            int x0 = WorldWrap.ChunkDelta(corner.X - (Corner.X << level), 0) * perChunk - 1, y0 = (corner.Y - (Corner.Y << level)) * perChunk - 1,
                z0 = WorldWrap.ChunkDelta(corner.Z - (Corner.Z << level), 0) * perChunk - 1, last = SkyLight.Size - count;
            if (!_known || x0 < 0 || y0 < 0 || z0 < 0 || x0 > last || y0 > last || z0 > last) return false;
            for (int z = 0; z < count; z++)
            for (int y = 0; y < count; y++)
            for (int x = 0; x < count; x++)
                cells[(z * count + y) * count + x] = (byte)(Cells[SkyLight.Index(x0 + x, y0 + y, z0 + z)] / 4);
            return true;
        }
    }
}
