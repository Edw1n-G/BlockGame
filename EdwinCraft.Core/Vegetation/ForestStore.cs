namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// Saves a <see cref="Forest"/> as <c>trees.bin</c> in a world's save folder: the vegetation tiles already planted
/// and every tree in them (cell, species name, seed, maturity, cut branch keys). Little-endian binary with a version number;
/// a missing or broken file just means the trees are placed again from the seed.
/// </summary>
public static class ForestStore
{
    public const string FileName = "trees.bin";
    private const uint Magic = 0x52544345; // "ECTR"
    private const int Version = 2;
    // Version 1 kept the decided placement cells per 16×16 column instead of planted tiles.
    private const int ColumnVersion = 1;

    public static void Save(Forest forest, string directory)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, FileName);
        string temp = path + ".tmp";
        var regions = forest.RegionsToSave.ToList();
        var names = regions.SelectMany(r => r.Trees).Select(t => t.Species.Name).Distinct().ToList();
        using (var stream = File.Create(temp))
        using (var writer = new BinaryWriter(stream))
        {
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
                }
            }
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Loads saved regions into <paramref name="forest"/>; false when there is no readable file.</summary>
    public static bool TryLoad(Forest forest, string directory)
    {
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) return false;
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            if (reader.ReadUInt32() != Magic) return false;
            int version = reader.ReadInt32();
            if (version is not (Version or ColumnVersion)) return false;
            var names = new string[reader.ReadInt32()];
            for (int i = 0; i < names.Length; i++) names[i] = reader.ReadString();
            var planted = new List<VegetationTile>();
            var oldDecided = new List<((int, int), int)>();
            if (version == Version)
            {
                for (int n = reader.ReadInt32(); n > 0; n--)
                    planted.Add(new VegetationTile(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()));
                for (int n = reader.ReadInt32(); n > 0; n--)
                    oldDecided.Add(((reader.ReadInt32(), reader.ReadInt32()), reader.ReadInt32()));
            }
            var trees = new List<(int, int, int, string, uint, float, uint[])>();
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
                    trees.Add((x, y, z, species, seed, maturity, removed));
                }
            }
            forest.Restore(planted, oldDecided, trees);
            return true;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or IndexOutOfRangeException)
        {
            Console.Error.WriteLine($"[Trees] {path} could not be read ({e.Message}); trees are placed again");
            return false;
        }
    }
}
