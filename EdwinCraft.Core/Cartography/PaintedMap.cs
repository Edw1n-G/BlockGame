using System.IO.Compression;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Persistence;

namespace EdwinCraft.Core.Cartography;

/// <summary>How the slope of the land is drawn.</summary>
public enum MapRelief : byte { Flat, Lit, Shaded }

/// <summary>
/// The land in one cell of a map, in one byte; the default value is blank paper. Its paint is remembered also while it
/// is only sketched with ink, so that it can be colored later.
/// </summary>
public readonly record struct MapLand(byte Value)
{
    private const int PaintBits = 0xF, ColoredBit = 0x10, LineBit = 0x80, ReliefShift = 5;

    /// <param name="paint">A paint of <see cref="MapPaints.All"/>, but not the ink.</param>
    /// <param name="line">Whether an ink line runs through: a coast or a contour.</param>
    public MapLand(int paint, MapRelief relief, bool line, bool colored = false)
        : this((byte)(paint & PaintBits | (colored ? ColoredBit : 0) | (int)relief << ReliefShift | (line ? LineBit : 0))) { }

    public bool IsBlank => Paint == 0;
    public int Paint => Value & PaintBits;
    public bool Colored => (Value & ColoredBit) != 0;
    public bool Line => (Value & LineBit) != 0;
    public MapRelief Relief => (MapRelief)(Value >> ReliefShift & 3);

    public MapLand AsColored() => new((byte)(Value | ColoredBit));
}

/// <summary>
/// What a player has drawn of a world. It has two layers: the land as it was sketched and colored while walking, and
/// above it what was drawn by hand. A cell stands for <see cref="CellBlocks"/> blocks in both directions, so x, z of a cell are
/// those of its first block divided by that. There is one drawing per player and world, whichever map they look at it with.
/// </summary>
public sealed class PaintedMap
{
    public const int CellBlocks = 2;
    /// <summary>Cells along the edge of a sheet, in which the drawing is kept and saved.</summary>
    public const int SheetSize = 64;
    public const string FileName = "map.bin";

    private const int SheetCells = SheetSize * SheetSize;
    private const uint Magic = 0x50414D45; // "EMAP"
    private const byte FormatVersion = 1;

    private sealed class Sheet
    {
        // The land and behind it what was drawn by hand: 0 for nothing, else the paint + 1.
        public readonly byte[] Cells = new byte[2 * SheetCells];
        public byte[]? Packed;
    }

    private readonly Dictionary<(int X, int Z), Sheet> _sheets = [];
    private bool _drawsItself = true;

    /// <summary>Changes with every change of the drawing.</summary>
    public int Version { get; private set; }
    /// <summary>Whether there is something to save.</summary>
    public bool Unsaved { get; set; }

    /// <summary>Whether the land around the player is drawn by itself.</summary>
    public bool DrawsItself
    {
        get => _drawsItself;
        set
        {
            Unsaved |= value != _drawsItself;
            _drawsItself = value;
        }
    }

    /// <summary>The cell a block is in; the same one for all copies of the block in a world that wraps around.</summary>
    public static int CellOf(int block) => WorldWrap.Block(block) >> 1;

    private static int Canonical(int cell) => CellOf(cell * CellBlocks);

    public MapLand Land(int x, int z) => new(Get(x, z, 0));

    /// <summary>What was drawn by hand in a cell, as a paint of <see cref="MapPaints.All"/>; null for nothing.</summary>
    public int? Drawn(int x, int z) => Get(x, z, SheetCells) is var paint and not 0 ? paint - 1 : null;

    public void SetLand(int x, int z, MapLand land) => Set(x, z, 0, land.Value);

    public void Draw(int x, int z, int? paint) => Set(x, z, SheetCells, (byte)(paint + 1 ?? 0));

    private byte Get(int x, int z, int layer)
    {
        (x, z) = (Canonical(x), Canonical(z));
        return _sheets.TryGetValue((x >> 6, z >> 6), out var sheet) ? sheet.Cells[layer + Index(x, z)] : (byte)0;
    }

    private void Set(int x, int z, int layer, byte value)
    {
        (x, z) = (Canonical(x), Canonical(z));
        if (!_sheets.TryGetValue((x >> 6, z >> 6), out var sheet))
        {
            if (value == 0) return;
            _sheets[(x >> 6, z >> 6)] = sheet = new Sheet();
        }
        ref byte cell = ref sheet.Cells[layer + Index(x, z)];
        if (cell == value) return;
        cell = value;
        sheet.Packed = null;
        Version++;
        Unsaved = true;
    }

    private static int Index(int x, int z) => (z & SheetSize - 1) * SheetSize + (x & SheetSize - 1);

    /// <summary>Writes the drawing and how much of each opened pot is used. Paints are saved by name. Throws like <see cref="SafeFile.Write"/>.</summary>
    public void Save(string path, MapPaints paints, IReadOnlyList<int> used) => SafeFile.Write(path, stream =>
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(FormatVersion);
        writer.Write(DrawsItself);
        writer.Write((byte)paints.All.Count);
        for (int i = 0; i < paints.All.Count; i++)
        {
            writer.Write(paints.All[i].Name);
            writer.Write(used[i]);
        }
        writer.Write(_sheets.Count);
        foreach (var ((x, z), sheet) in _sheets)
        {
            // Only what was drawn on since the last time is packed again.
            sheet.Packed ??= Pack(sheet.Cells);
            writer.Write(x);
            writer.Write(z);
            writer.Write(sheet.Packed.Length);
            writer.Write(sheet.Packed);
        }
    });

    /// <summary>
    /// A saved drawing and how much of each opened pot was used; a new one when there is no file. What was painted with
    /// a paint that is gone becomes blank. Throws <see cref="InvalidDataException"/> for a broken file.
    /// </summary>
    public static (PaintedMap Map, int[] Used) Load(string path, MapPaints paints)
    {
        var saved = SafeFile.Read(path, stream =>
        {
            using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != Magic || reader.ReadByte() != FormatVersion) throw new InvalidDataException("not a map of this version");
            var map = new PaintedMap { _drawsItself = reader.ReadBoolean() };
            var used = new int[paints.All.Count];
            var now = new int[reader.ReadByte()];
            for (int i = 0; i < now.Length; i++)
            {
                string name = reader.ReadString();
                int spent = reader.ReadInt32();
                now[i] = paints.All.ToList().FindIndex(paint => paint.Name == name);
                if (now[i] >= 0) used[now[i]] = Math.Clamp(spent, 0, MapPainter.CellsPerPot - 1);
            }
            bool same = now.SequenceEqual(Enumerable.Range(0, now.Length));
            for (int left = reader.ReadInt32(); left > 0; left--)
            {
                var place = (reader.ReadInt32(), reader.ReadInt32());
                var sheet = new Sheet();
                Unpack(reader.ReadBytes(reader.ReadInt32()), sheet.Cells);
                if (!same) Rename(sheet.Cells, now);
                map._sheets[place] = sheet;
            }
            return Tuple.Create(map, used);
        });
        return saved == null ? (new PaintedMap(), new int[paints.All.Count]) : (saved.Item1, saved.Item2);
    }

    private static void Rename(byte[] cells, int[] now)
    {
        for (int i = 0; i < SheetCells; i++)
        {
            var land = new MapLand(cells[i]);
            int paint = land.Paint < now.Length ? now[land.Paint] : -1;
            cells[i] = land.IsBlank || paint <= 0 ? (byte)0 : new MapLand(paint, land.Relief, land.Line, land.Colored).Value;
            ref byte drawn = ref cells[SheetCells + i];
            if (drawn != 0) drawn = (byte)(drawn <= now.Length ? now[drawn - 1] + 1 : 0);
        }
    }

    private static byte[] Pack(byte[] cells)
    {
        var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Fastest)) deflate.Write(cells);
        return packed.ToArray();
    }

    private static void Unpack(byte[] packed, byte[] cells)
    {
        using var deflate = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
        deflate.ReadExactly(cells);
    }
}
