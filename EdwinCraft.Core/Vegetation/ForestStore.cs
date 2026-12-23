using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// Saves a <see cref="Forest"/> as <c>trees.bin</c> in a world's save folder: the vegetation tiles already planted
/// and every tree in them (cell, species name, seed, maturity, cut branch keys, picked fruit). Little-endian binary with a version number;
/// when the file and the version before it are missing or broken, the trees are placed again from the seed.
/// </summary>
public static class ForestStore
{
    public const string FileName = "trees.bin";
    private const uint Magic = 0x52544345; // "ECTR"
    private const int Version = 3;
    // Version 2 knew no picked fruit.
    private const int FruitlessVersion = 2;
    // Version 1 kept the decided placement cells per 16×16 column instead of planted tiles.
    private const int ColumnVersion = 1;

    private sealed record Contents(List<VegetationTile> Planted, List<((int, int), int)> OldDecided,
        List<(int, int, int, string, uint, float, uint[], (uint, float)[])> Trees);

    public static void Save(Forest forest, string directory)
    {
        Directory.CreateDirectory(directory);
        var regions = forest.RegionsToSave.ToList();
        var names = regions.SelectMany(r => r.Trees).Select(t => t.Species.Name).Distinct().ToList();
        SafeFile.Write(Path.Combine(directory, FileName), stream =>
        {
            using var writer = new BinaryWriter(stream);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(names.Count);
            foreach (string name in names) writer.Write(name);
            writer.Write(forest.PlantedTiles.Count);
            foreach (var tile in forest.PlantedTiles)
            {
                writer.Write(tile.X);
                writer.Write(tile.Y);
                writer.Write(tile.Z);
            }
            writer.Write(forest.OldDecided.Count);
            foreach (var (column, cells) in forest.OldDecided)
            {
                writer.Write(column.X);
                writer.Write(column.Z);
                writer.Write(cells);
            }
            writer.Write(regions.Count);
            foreach (var region in regions)
            {
                writer.Write(region.Trees.Count);
                foreach (var tree in region.Trees)
                {
                    writer.Write(tree.X);
                    writer.Write(tree.Y);
                    writer.Write(tree.Z);
                    writer.Write((ushort)names.IndexOf(tree.Species.Name));
                    writer.Write(tree.Seed);
                    writer.Write(tree.Maturity);
                    writer.Write((ushort)tree.Removed.Count);
                    foreach (uint key in tree.Removed) writer.Write(key);
                    writer.Write((ushort)tree.Picked.Count);
                    foreach (var (fruit, seconds) in forest.PickedToSave(tree))
                    {
                        writer.Write(fruit);
                        writer.Write(seconds);
                    }
                }
            }
        });
    }

    /// <summary>Loads saved regions into <paramref name="forest"/>; false when there is no readable file.</summary>
    public static bool TryLoad(Forest forest, string directory)
    {
        string path = Path.Combine(directory, FileName);
        try
        {
            if (SafeFile.Read(path, Read) is not { } saved) return false;
            forest.Restore(saved.Planted, saved.OldDecided, saved.Trees);
            return true;
        }
        catch (InvalidDataException e)
        {
            Console.Error.WriteLine($"[Trees] {e.Message}; trees are placed again");
            return false;
        }

        static Contents? Read(Stream stream)
        {
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != Magic) return null;
            int version = reader.ReadInt32();
            if (version is not (Version or FruitlessVersion or ColumnVersion)) return null;
            var names = new string[reader.ReadInt32()];
            for (int i = 0; i < names.Length; i++) names[i] = reader.ReadString();
            var planted = new List<VegetationTile>();
            var oldDecided = new List<((int, int), int)>();
            if (version != ColumnVersion)
            {
                for (int n = reader.ReadInt32(); n > 0; n--)
                    planted.Add(new VegetationTile(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
                for (int n = reader.ReadInt32(); n > 0; n--)
                    oldDecided.Add(((reader.ReadInt32(), reader.ReadInt32()), reader.ReadInt32()));
            }
            var trees = new List<(int, int, int, string, uint, float, uint[], (uint, float)[])>();
            int regions = reader.ReadInt32();
            for (int r = 0; r < regions; r++)
            {
                if (version == ColumnVersion) oldDecided.Add(((reader.ReadInt32(), reader.ReadInt32()), reader.ReadInt32()));
                int count = reader.ReadInt32();
                for (int t = 0; t < count; t++)
                {
                    int x = reader.ReadInt32(), y = reader.ReadInt32(), z = reader.ReadInt32();
                    string species = names[reader.ReadUInt16()];
                    uint seed = reader.ReadUInt32();
                    float maturity = reader.ReadSingle();
                    var removed = new uint[reader.ReadUInt16()];
                    for (int k = 0; k < removed.Length; k++) removed[k] = reader.ReadUInt32();
                    var picked = new (uint, float)[version == Version ? reader.ReadUInt16() : 0];
                    for (int k = 0; k < picked.Length; k++) picked[k] = (reader.ReadUInt32(), reader.ReadSingle());
                    trees.Add((x, y, z, species, seed, maturity, removed, picked));
                }
            }
            return new Contents(planted, oldDecided, trees);
        }
    }
}
