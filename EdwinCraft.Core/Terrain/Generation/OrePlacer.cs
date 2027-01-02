using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Terrain.Generation;

/// <summary>
/// Scatters ore veins (<see cref="OreVein"/>, from the block files) through the stone of a generated chunk. Each vein is
/// a short random walk from a random cell that turns stone into ore; dirt, sand, air and water stay. The result depends
/// only on the seed and the chunk, so a chunk generates the same way every time. Veins stay inside their chunk, which
/// keeps generation independent of neighbours (veins at a border are just cut a little shorter).
/// </summary>
public static class OrePlacer
{
    /// <summary>Places every ore's veins into <paramref name="blocks"/> (a full-resolution chunk).</summary>
    /// <param name="lift">Veins reach so much higher than their block file says.</param>
    public static void Place(Span<ushort> blocks, IReadOnlyList<OreVein> ores, ushort stoneId, int seed,
        int chunkX, int chunkY, int chunkZ, int lift = 0)
    {
        int startY = chunkY * 16;
        for (int o = 0; o < ores.Count; o++)
        {
            var ore = ores[o];
            // Skip chunks entirely outside the ore's height band.
            if (startY + 15 < ore.MinY || startY > ore.MaxY + (long)lift) continue;
            ulong state = Hash(seed, chunkX, chunkY, chunkZ, ore.Seed);
            int veins = (int)ore.VeinsPerChunk;
            if (Next01(ref state) < ore.VeinsPerChunk - veins) veins++;
            for (int v = 0; v < veins; v++)
            {
                int x = (int)(Next(ref state) & 15), y = (int)(Next(ref state) & 15), z = (int)(Next(ref state) & 15);
                for (int step = 0; step < ore.VeinSize; step++)
                {
                    int globalY = startY + y;
                    int i = ChunkData.ToIndex(x, y, z);
                    if (globalY >= ore.MinY && globalY <= ore.MaxY + (long)lift && blocks[i] == stoneId) blocks[i] = ore.BlockId;
                    // Walk one block in a random direction, staying inside the chunk.
                    switch (Next(ref state) % 6)
                    {
                        case 0: x = Math.Min(15, x + 1); break;
                        case 1: x = Math.Max(0, x - 1); break;
                        case 2: y = Math.Min(15, y + 1); break;
                        case 3: y = Math.Max(0, y - 1); break;
                        case 4: z = Math.Min(15, z + 1); break;
                        default: z = Math.Max(0, z - 1); break;
                    }
                }
            }
        }
    }

    private static ulong Hash(int seed, int x, int y, int z, int salt)
    {
        ulong h = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL;
        h ^= (ulong)(uint)x * 0xC2B2AE3D27D4EB4FUL;
        h ^= (ulong)(uint)y * 0x165667B19E3779F9UL;
        h ^= (ulong)(uint)z * 0x27D4EB2F165667C5UL;
        h ^= (ulong)(uint)salt * 0x94D049BB133111EBUL;
        return h;
    }

    // SplitMix64: small, fast and good enough for scattering.
    private static ulong Next(ref ulong state)
    {
        ulong z = state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private static float Next01(ref ulong state) => (Next(ref state) >> 40) / (float)(1 << 24);
}
