using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Societies;

/// <summary>
/// Tells what players built and want to keep from what they left lying about. A chest, bed, workbench or the like
/// (<see cref="CampTag"/>) makes a camp: it, all that is joined to it and the ground around stay. So does a larger
/// building without any of them. Heaped up earth, sand, snow and logs and builds of a few blocks may be built over.
/// Compares the chunks players changed with what the generator makes there, so nothing has to be remembered. Any thread.
/// </summary>
public sealed class PlayerCamps(IEditedTerrain edits, TerrainGenerator terrain, BlockRegistry registry)
{
    /// <summary>Blocks that say: someone lives here.</summary>
    public const string CampTag = "tag:camp";
    /// <summary>Blocks that lie about; they alone never make a building.</summary>
    public const string LooseTag = "tag:loose";
    /// <summary>A build of so many blocks may be built over.</summary>
    public const int FewBlocks = 24;
    /// <summary>The ground around a camp that belongs to it.</summary>
    public const int Distance = 8;
    // How far around a place builds are followed, to see how large they are.
    private const int Around = 16;

    private readonly bool[] _camp = Tagged(registry, CampTag), _loose = Tagged(registry, LooseTag), _field = Tagged(registry, "tag:field");

    private static bool[] Tagged(BlockRegistry registry, string tag) => [.. Enumerable.Range(0, registry.BlockCount).Select(id => registry.HasTag((ushort)id, tag))];

    /// <summary>Whether a settlement may put a building there, or change the one that stands there.</summary>
    public bool Leaves(StructureSite site)
    {
        var (minX, minY, minZ) = (site.X, site.MinY, site.Z);
        var (maxX, maxY, maxZ) = (site.X + site.SizeX - 1, site.MaxY, site.Z + site.SizeZ - 1);
        var placed = Placed(minX - Around, minY - Around, minZ - Around, maxX + Around, maxY + Around, maxZ + Around);
        while (placed.Count > 0)
        {
            var first = placed.First().Key;
            var open = new Queue<(int X, int Y, int Z)>([first]);
            int blocks = 0;
            bool camp = false, inside = false, near = false;
            Take(first);
            while (open.TryDequeue(out var at))
            {
                Next((at.X - 1, at.Y, at.Z));
                Next((at.X + 1, at.Y, at.Z));
                Next((at.X, at.Y - 1, at.Z));
                Next((at.X, at.Y + 1, at.Z));
                Next((at.X, at.Y, at.Z - 1));
                Next((at.X, at.Y, at.Z + 1));
            }
            if (near || inside && (camp || blocks > FewBlocks)) return false;

            void Next((int X, int Y, int Z) at)
            {
                if (!placed.ContainsKey(at)) return;
                open.Enqueue(at);
                Take(at);
            }

            void Take((int X, int Y, int Z) at)
            {
                placed.Remove(at, out ushort block);
                if (!_loose[block]) blocks++;
                inside |= IsWithin(at, 0);
                if (!_camp[block]) return;
                camp = true;
                near |= IsWithin(at, Distance);
            }
        }
        return true;

        bool IsWithin((int X, int Y, int Z) at, int distance) => at.X >= minX - distance && at.X <= maxX + distance
            && at.Y >= minY - distance && at.Y <= maxY + distance && at.Z >= minZ - distance && at.Z <= maxZ + distance;
    }

    // The blocks in a box that the generator would not have put there.
    private Dictionary<(int X, int Y, int Z), ushort> Placed(int minX, int minY, int minZ, int maxX, int maxY, int maxZ)
    {
        var placed = new Dictionary<(int, int, int), ushort>();
        for (int cx = minX >> 4; cx <= maxX >> 4; cx++)
        for (int cy = minY >> 4; cy <= maxY >> 4; cy++)
        for (int cz = minZ >> 4; cz <= maxZ >> 4; cz++)
        {
            var coord = new ChunkCoord(WorldWrap.Chunk(cx, 0), cy, WorldWrap.Chunk(cz, 0), 0);
            if (edits.Edited(coord) is not { } edited) continue;
            var natural = terrain.GenerateChunk(coord);
            var sites = terrain.Structures?.InRegion(StructurePlacement.Region(coord.X * 16), StructurePlacement.Region(coord.Z * 16)).Sites ?? [];
            for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
            for (int z = 0; z < 16; z++)
            {
                ushort block = edited.GetBlock(x, y, z);
                if (block == 0 || block == natural.GetBlock(x, y, z) || registry.IsFluid(block)) continue;
                // What villagers and visitors change in a house of the settlement is no build of its own, but a chest someone put there is theirs.
                if ((!_camp[block] || _field[block]) && sites.Any(site => site.Meets(coord.X * 16 + x, cy * 16 + y, coord.Z * 16 + z, coord.X * 16 + x, cy * 16 + y, coord.Z * 16 + z))) continue;
                placed[(cx * 16 + x, cy * 16 + y, cz * 16 + z)] = block;
            }
        }
        return placed;
    }
}
