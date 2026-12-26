using EdwinCraft.Core.Common;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Tests;

/// <summary>The flood that decides which chunks could be seen; the world is a function from cells to "open".</summary>
public class ChunkSightTests
{
    private const int Radius = 5;

    private static (ChunkCoord Chunk, int Cell) Place(int x, int y, int z)
    {
        var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
        return (ChunkData.WorldToChunkCoord(x, y, z), ChunkData.ToIndex(lx, ly, lz));
    }

    private static ushort[] Cells(ChunkCoord chunk, Func<int, int, int, bool> open)
    {
        var cells = new ushort[256];
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
            if (open(chunk.X * 16 + x, chunk.Y * 16 + y, chunk.Z * 16 + z)) cells[x * 16 + y] |= (ushort)(1 << z);
        return cells;
    }

    private static void AdmitAround(ChunkSight sight, ChunkCoord center)
    {
        foreach (var coord in ChunkSelection.Calculate(center, Radius, Radius)) sight.Admit(coord);
    }

    /// <summary>Loads what is wanted until nothing more is, and returns it.</summary>
    private static HashSet<ChunkCoord> Load(ChunkSight sight, Func<int, int, int, bool> open, Random? order = null)
    {
        var loaded = new HashSet<ChunkCoord>();
        var waiting = new List<ChunkCoord>(sight.Advance());
        while (waiting.Count > 0)
        {
            int next = order?.Next(waiting.Count) ?? 0;
            var coord = waiting[next];
            waiting.RemoveAt(next);
            Assert.True(loaded.Add(coord), "asked for twice");
            sight.Open(coord, Cells(coord, open));
            waiting.AddRange(sight.Advance());
        }
        return loaded;
    }

    private static HashSet<ChunkCoord> LoadFrom(int x, int y, int z, Func<int, int, int, bool> open, Random? order = null)
    {
        var sight = new ChunkSight();
        var (chunk, cell) = Place(x, y, z);
        AdmitAround(sight, chunk);
        sight.LookFrom(chunk, cell);
        return Load(sight, open, order);
    }

    // A meadow at y 0 with a cave at y -40 to -34 below it.
    private static bool Meadow(int x, int y, int z) => y >= 0 || y is >= -40 and < -34;

    [Fact]
    public void ACaveBelowAMeadowIsNotLoaded()
    {
        var loaded = LoadFrom(8, 2, 8, Meadow);
        Assert.Equal(ChunkSelection.Calculate(new(0, 0, 0, 0), Radius, Radius).Where(c => c.Y >= -2).ToHashSet(), loaded.Where(c => c.Y >= -2).ToHashSet());
        // The ground's surface is in y -1, the ring one below; the cave is in -3.
        Assert.DoesNotContain(loaded, c => c.Y < -2);
    }

    [Fact]
    public void TheMeadowAboveACaveIsNotLoaded()
    {
        var loaded = LoadFrom(8, -36, 8, Meadow);
        Assert.Contains(new ChunkCoord(3, -3, 0, 0), loaded);
        Assert.DoesNotContain(loaded, c => c.Y >= 0);
    }

    [Fact]
    public void AnEnclosedPlayerHasTheRingAround()
    {
        var loaded = LoadFrom(8, 8, 8, (x, y, z) => (x, y, z) == (8, 8, 8));
        Assert.Equal(27, loaded.Count);
    }

    [Fact]
    public void DiggingThroughLoadsTheCave()
    {
        var sight = new ChunkSight();
        var (chunk, cell) = Place(8, 2, 8);
        AdmitAround(sight, chunk);
        sight.LookFrom(chunk, cell);
        var loaded = Load(sight, Meadow);
        for (int y = -1; y >= -34; y--)
        {
            // The ring reaches one chunk below the one being dug in.
            if (y >= -32) Assert.DoesNotContain(new ChunkCoord(0, -4, 0, 0), loaded);
            (chunk, cell) = Place(8, y, 8);
            sight.OpenCell(chunk, cell);
            loaded.UnionWith(Load(sight, Meadow));
        }
        Assert.Contains(new ChunkCoord(0, -3, 0, 0), loaded);
        Assert.Contains(new ChunkCoord(0, -4, 0, 0), loaded);
    }

    [Fact]
    public void ATunnelThatTurnsBackIsLoadedOnlyFromItsShaft()
    {
        // A shaft down from the meadow, and a tunnel from its end back below the player, who cannot look around the corner.
        static bool Open(int x, int y, int z) => y >= 0 || z == 8 && (x == 40 && y >= -40 || y == -40 && x is >= -60 and <= 40);
        var tunnel = new ChunkCoord(-1, -3, 0, 0);
        var sight = new ChunkSight();
        AdmitAround(sight, new(0, 0, 0, 0));
        var (chunk, cell) = Place(8, 2, 8);
        sight.LookFrom(chunk, cell);
        var loaded = Load(sight, Open);
        Assert.Contains(new ChunkCoord(2, -3, 0, 0), loaded);
        Assert.DoesNotContain(tunnel, loaded);
        (chunk, cell) = Place(40, -40, 8);
        sight.LookFrom(chunk, cell);
        Assert.Contains(tunnel, Load(sight, Open));
    }

    [Fact]
    public void AnotherPlaceInTheSameChunkIsLookedFromToo()
    {
        // Two floors in one chunk; only the lower one goes on to the side.
        static bool Open(int x, int y, int z) => y == 12 && x is >= 4 and < 12 && z is >= 4 and < 12 || y == 4;
        var sight = new ChunkSight();
        AdmitAround(sight, new(0, 0, 0, 0));
        var (chunk, cell) = Place(8, 12, 8);
        sight.LookFrom(chunk, cell);
        var loaded = Load(sight, Open);
        Assert.Equal(27, loaded.Count);
        (chunk, cell) = Place(8, 4, 8);
        sight.LookFrom(chunk, cell);
        Assert.Contains(new ChunkCoord(3, 0, 0, 0), Load(sight, Open));
    }

    [Fact]
    public void ChunksAdmittedLaterAreFound()
    {
        var sight = new ChunkSight();
        var (chunk, cell) = Place(8, 2, 8);
        sight.LookFrom(chunk, cell);
        Assert.Empty(sight.Advance());
        var all = ChunkSelection.Calculate(chunk, Radius, Radius);
        var loaded = new HashSet<ChunkCoord>();
        // From far to near, which is the hardest order.
        foreach (var coord in all.OrderByDescending(c => Math.Abs(c.X) + Math.Abs(c.Y) + Math.Abs(c.Z)))
        {
            sight.Admit(coord);
            loaded.UnionWith(Load(sight, Meadow));
        }
        Assert.Equal(LoadFrom(8, 2, 8, Meadow), loaded);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EverythingOnAStraightLineFromTheEyesIsLoadedWithItsNeighbors(int seed)
    {
        // Rock with many holes: random boxes, some of them long.
        var random = new Random(seed);
        var holes = Enumerable.Range(0, 500).Select(_ =>
        {
            int Size() => random.Next(3) == 0 ? random.Next(8, 60) : random.Next(1, 8);
            var (x, y, z) = (random.Next(-90, 90), random.Next(-90, 90), random.Next(-90, 90));
            return (x: x, y: y, z: z, X: x + Size(), Y: y + Size(), Z: z + Size());
        }).Append((x: 4, y: 4, z: 4, X: 12, Y: 12, Z: 12)).ToArray();
        const int Half = 160;
        var open = new bool[2 * Half, 2 * Half, 2 * Half];
        foreach (var h in holes)
            for (int x = h.x; x < h.X; x++) for (int y = h.y; y < h.Y; y++) for (int z = h.z; z < h.Z; z++) open[x + Half, y + Half, z + Half] = true;
        bool Open(int x, int y, int z) => Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) < Half && open[x + Half, y + Half, z + Half];

        var region = ChunkSelection.Calculate(new(0, 0, 0, 0), Radius, Radius);
        var loaded = LoadFrom(8, 8, 8, Open);
        // The order in which chunks arrive makes no difference.
        Assert.Equal(loaded, LoadFrom(8, 8, 8, Open, random));
        Assert.True(loaded.Count < region.Count);

        var seen = new HashSet<ChunkCoord>();
        for (int ray = 0; ray < 20_000; ray++)
        {
            double[] direction = [random.NextDouble() - .5, random.NextDouble() - .5, random.NextDouble() - .5];
            // Anywhere in the hole around the eyes, as the player moves within the chunk.
            double[] at = [4 + 8 * random.NextDouble(), 4 + 8 * random.NextDouble(), 4 + 8 * random.NextDouble()];
            int[] cell = [(int)at[0], (int)at[1], (int)at[2]];
            while (true)
            {
                var chunk = ChunkData.WorldToChunkCoord(cell[0], cell[1], cell[2]);
                if (!region.Contains(chunk)) break;
                if (seen.Add(chunk)) for (int dx = -1; dx <= 1; dx++) for (int dy = -1; dy <= 1; dy++) for (int dz = -1; dz <= 1; dz++)
                {
                    var near = new ChunkCoord(chunk.X + dx, chunk.Y + dy, chunk.Z + dz, 0);
                    Assert.True(loaded.Contains(near) || !region.Contains(near), $"{near} next to {chunk} is missing");
                }
                if (!Open(cell[0], cell[1], cell[2])) break;
                int axis = 0;
                double nearest = double.MaxValue;
                for (int i = 0; i < 3; i++)
                {
                    double distance = ((direction[i] > 0 ? cell[i] + 1 : cell[i]) - at[i]) / direction[i];
                    if (distance < nearest) (axis, nearest) = (i, distance);
                }
                cell[axis] += Math.Sign(direction[axis]);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWalkHasEverythingAFreshStartWouldHave(bool lookFirst)
    {
        // Hills with a tunnel through them, so that there is something new behind every one.
        static bool Open(int x, int y, int z) =>
            y > 20 * Math.Sin(x / 13.0) * Math.Cos(z / 17.0) || Math.Abs(y + 4) < 3 && Math.Abs(z - 8) < 3;
        var sight = new ChunkSight();
        var region = new HashSet<ChunkCoord>();
        var loaded = new HashSet<ChunkCoord>();
        for (int step = 0; step < 8; step++)
        {
            int x = 8 + step * 16, y = -4, z = 8;
            var (chunk, cell) = Place(x, y, z);
            if (lookFirst) sight.LookFrom(chunk, cell);
            var next = ChunkSelection.Calculate(chunk, Radius, Radius);
            foreach (var coord in next.Except(region)) sight.Admit(coord);
            foreach (var coord in region.Except(next)) { sight.Remove(coord); loaded.Remove(coord); }
            region = next;
            if (!lookFirst) sight.LookFrom(chunk, cell);
            foreach (var coord in Load(sight, Open)) Assert.True(loaded.Add(coord), $"{coord} asked for twice");
            Assert.Subset(loaded, LoadFrom(x, y, z, Open));
            Assert.Subset(region, loaded);
        }
    }

    [Fact]
    public void OpenCellsFollowTheTableAndTheBlockOrder()
    {
        var blocks = new ushort[ChunkData.BlockCount];
        Array.Fill(blocks, (ushort)1);
        blocks[ChunkData.ToIndex(3, 4, 5)] = 0;
        blocks[ChunkData.ToIndex(3, 4, 6)] = 2;
        blocks[ChunkData.ToIndex(3, 4, 7)] = 9; // unknown
        var cells = ChunkSight.OpenCells(blocks, [true, false, true])!;
        Assert.Equal(0b110_0000, cells[3 * 16 + 4]);
        Assert.Equal(1, cells.Count(row => row != 0));
        Assert.Null(ChunkSight.OpenCells(null, []));
    }
}
