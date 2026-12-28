using System.Text.Json;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;

namespace EdwinCraft.Core.Cartography;

/// <summary>Something to draw on a map with: ink or a paint.</summary>
/// <param name="Item">What the player carries.</param>
/// <param name="Name">Its block name, for saving.</param>
/// <param name="Color">How it looks on the paper.</param>
public sealed record MapPaint(ushort Item, string Name, UiColor Color);

/// <summary>
/// What maps are drawn with, from <c>Content/&lt;Namespace&gt;/Map/*.json</c>: the ink, the paints and which blocks are
/// painted with which. Paints are known by their place in <see cref="All"/>, where the ink is the first.
/// </summary>
public sealed class MapPaints
{
    public const string Folder = "Map";
    public const int Ink = 0;
    /// <summary>How many paints fit into a <see cref="MapLand"/>.</summary>
    public const int MaxPaints = 15;

    private readonly byte[] _ofBlock;

    /// <summary>The item that is a map.</summary>
    public ushort Map { get; }
    public UiColor Paper { get; }
    /// <summary>The ink and then the paints.</summary>
    public IReadOnlyList<MapPaint> All { get; }

    /// <param name="ofBlock">For each block ID its paint; 0 for one that maps do not show.</param>
    public MapPaints(ushort map, UiColor paper, IReadOnlyList<MapPaint> all, byte[] ofBlock) => (Map, Paper, All, _ofBlock) = (map, paper, all, ofBlock);

    /// <summary>The paint of a block; 0 when maps look through it.</summary>
    public int Of(ushort block) => block < _ofBlock.Length ? _ofBlock[block] : 0;

    private sealed record InkFile(string? Item, string? Color);
    private sealed record PaintFile(string? Item, string? Color, string[]? Blocks);
    private sealed record PaintsFile(string? Map, string? Paper, InkFile? Ink, PaintFile[]? Paints);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// Reads the files of every namespace. A later one can name another map, paper or ink, and add paints and blocks. Blocks and
    /// paints that do not exist are left out. Null without a map or an ink.
    /// </summary>
    public static MapPaints? Load(BlockRegistry registry, string? contentRoot = null)
    {
        ushort map = 0;
        UiColor paper = default;
        MapPaint? ink = null;
        var paints = new List<MapPaint>();
        var ofBlock = new byte[registry.BlockCount];
        foreach (var file in ContentFolders.Files(Folder, contentRoot))
            file.Read(text =>
            {
                var read = JsonSerializer.Deserialize<PaintsFile>(text, JsonOptions) ?? throw new InvalidDataException("the file is empty");
                if (read.Map != null) map = IdOf(read.Map);
                if (read.Paper != null) paper = UiColor.Parse(read.Paper);
                if (read.Ink != null) ink = Paint(read.Ink.Item, read.Ink.Color);
                foreach (var entry in read.Paints ?? [])
                {
                    if (Paint(entry.Item, entry.Color) is not { } paint) continue;
                    int index = paints.FindIndex(known => known.Item == paint.Item);
                    if (index >= 0) paints[index] = paint;
                    else
                    {
                        if (paints.Count == MaxPaints) throw new InvalidDataException($"there are more than {MaxPaints} paints");
                        index = paints.Count;
                        paints.Add(paint);
                    }
                    foreach (string block in entry.Blocks ?? [])
                        if (IdOf(block) is var id and not 0) ofBlock[id] = (byte)(index + 1);
                }
                return true;
            });
        if (map == 0 || ink == null) return null;
        for (ushort id = 1; id < ofBlock.Length; id++)
            if (ofBlock[id] == 0) ofBlock[id] = ofBlock[MadeOf(id)];
        return new MapPaints(map, paper, [ink, .. paints], ofBlock);

        ushort IdOf(string name) => registry.TryGetBlockId(name.Trim().ToLowerInvariant(), out ushort id) ? id : (ushort)0;

        MapPaint? Paint(string? item, string? color)
        {
            if (string.IsNullOrWhiteSpace(item)) throw new InvalidDataException("ink and paints need an \"item\"");
            var parsed = UiColor.Parse(color);
            return IdOf(item) is var id and not 0 ? new MapPaint(id, registry.GetBlockName(id)!, parsed) : null;
        }

        // A slab says what it is half of; stairs only by their name.
        ushort MadeOf(ushort id)
        {
            if (registry.SlabOf(id) is { } slab) return slab.Full;
            if (registry.StairsOf(id) is not { } stairs || registry.GetBlockName(stairs.Item) is not { } name) return 0;
            int end = name.LastIndexOf("_stairs", StringComparison.Ordinal);
            return end > 0 ? IdOf(name[..end]) : (ushort)0;
        }
    }
}
