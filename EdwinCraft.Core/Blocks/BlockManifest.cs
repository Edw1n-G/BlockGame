using System.Text;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// The registered blocks in ID order with a fingerprint over IDs, names and the properties that change the game. Two
/// sides with the same fingerprint agree on every block ID, so chunk data can be sent as raw IDs. A server and its
/// clients must match exactly for now (no ID remapping). Read-only: it copies what it needs from the registry.
/// </summary>
public sealed class BlockManifest
{
    /// <summary>Block names by ID (index 0 is air).</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>64-bit FNV-1a hash of the manifest's canonical text (see <see cref="CanonicalText"/>).</summary>
    public ulong Fingerprint { get; }

    /// <summary>One line per block: <c>id name solid|open transparent|opaque hardness light</c>, in ID order, then one per structure, cavern and biome file.</summary>
    public string CanonicalText { get; }

    private BlockManifest(IReadOnlyList<string> names, string text)
    {
        Names = names;
        CanonicalText = text;
        Fingerprint = Fnv1a64(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>Describes the blocks of <paramref name="registry"/>.</summary>
    public static BlockManifest From(BlockRegistry registry)
    {
        var names = new List<string>();
        var text = new StringBuilder();
        for (ushort id = 0; id < registry.BlockCount; id++)
        {
            string name = registry.GetBlockName(id) ?? "?";
            names.Add(name);
            text.Append(id).Append(' ').Append(name)
                .Append(registry.IsSolid(id) ? " solid" : " open")
                .Append(registry.IsTransparent(id) ? " transparent" : " opaque")
                .Append(' ').Append(registry.GetHardness(id).ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                .Append(' ').Append(registry.GetLightEmission(id))
                .Append('\n');
        }
        // Both sides generate the untouched terrain themselves, so they must build the same ground, houses and caverns.
        foreach (var structure in Terrain.Structures.StructureDefinition.Shipped) structure.AppendCanonicalText(text);
        foreach (var cavern in Terrain.Caverns.CavernDefinition.Shipped) cavern.AppendCanonicalText(text);
        foreach (var labyrinth in Terrain.Labyrinths.LabyrinthDefinition.Shipped) labyrinth.AppendCanonicalText(text);
        foreach (var surface in Terrain.Generation.BiomeSurfaceDefinition.Shipped) surface.AppendCanonicalText(text);
        return new BlockManifest(names, text.ToString());
    }

    private static ulong Fnv1a64(ReadOnlySpan<byte> data)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in data)
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash;
    }
}
