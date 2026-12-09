using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class GrassSpreadTests
{
    private const ushort Dirt = 1, Grass = 2, Stone = 4;

    private sealed class Blocks
    {
        public readonly Dictionary<(int, int, int), ushort> Map = new();
        public ushort Get(int x, int y, int z) => Map.GetValueOrDefault((x, y, z));
        public void Set(int x, int y, int z, ushort id) => Map[(x, y, z)] = id;
    }

    [Fact]
    public void DirtNextToGrassWithAirAboveGrows()
    {
        var b = new Blocks();
        b.Set(0, 0, 0, Dirt);
        b.Set(1, 0, 0, Grass);
        Assert.True(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));
        b.Map.Remove((1, 0, 0)); b.Set(1, 1, 1, Grass);          // one up, diagonal
        Assert.True(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));
        b.Map.Remove((1, 1, 1)); b.Set(-1, -1, 0, Grass);        // one down
        Assert.True(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));
    }

    [Fact]
    public void CoveredDirtLonelyDirtAndOtherBlocksStay()
    {
        var b = new Blocks();
        b.Set(0, 0, 0, Dirt);
        Assert.False(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));  // no grass nearby
        b.Set(1, 0, 0, Grass);
        b.Set(0, 1, 0, Stone);
        Assert.False(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));  // covered
        b.Map.Remove((0, 1, 0));
        b.Set(0, 0, 0, Stone);
        Assert.False(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));  // not dirt
        b.Set(0, 0, 0, Dirt);
        b.Map.Remove((1, 0, 0)); b.Set(2, 0, 0, Grass);
        Assert.False(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));  // two blocks away
        b.Set(0, -1, 0, Grass);
        Assert.False(GrassSpread.ShouldGrow(0, 0, 0, b.Get, Dirt, Grass));  // straight below does not count
    }

    [Fact]
    public void ABareDirtPatchSlowlyGrowsOverFromItsEdge()
    {
        var b = new Blocks();
        for (int x = -24; x <= 24; x++)
        for (int z = -24; z <= 24; z++)
            b.Set(x, 0, z, Dirt);
        b.Set(0, 0, 0, Grass);
        var spread = new GrassSpread();
        int grown = 0;
        for (int second = 0; second < 600; second++)
            grown += spread.Update(1f, new Vector3(0, 2, 0), b.Get, b.Set, Dirt, Grass);
        int grass = b.Map.Values.Count(v => v == Grass);
        Assert.Equal(grown + 1, grass);
        // Spreads, but over ten minutes not across the whole 49 x 49 patch.
        Assert.InRange(grass, 20, 49 * 49 - 1);
        Assert.Equal(Grass, b.Get(1, 0, 0) == Grass || b.Get(-1, 0, 0) == Grass || b.Get(0, 0, 1) == Grass || b.Get(0, 0, -1) == Grass ? Grass : Dirt);
    }

    [Fact]
    public void NothingHappensWithoutTimeOrBlockIds()
    {
        var b = new Blocks();
        b.Set(0, 0, 0, Dirt); b.Set(1, 0, 0, Grass);
        var spread = new GrassSpread();
        Assert.Equal(0, spread.Update(0, Vector3.Zero, b.Get, b.Set, Dirt, Grass));
        Assert.Equal(0, spread.Update(100, Vector3.Zero, b.Get, b.Set, 0, Grass));
    }
}

public class GrassSpreadColumnTests
{
    [Fact]
    public void DirtUnderATreeCrownStillGrows()
    {
        const ushort dirt = 1, grass = 2, leaves = 5;
        var map = new Dictionary<(int, int, int), ushort>();
        // Every column: leaves at y 6, dirt at y 0 with grass all around it.
        for (int x = -30; x <= 30; x++)
        for (int z = -30; z <= 30; z++)
        {
            map[(x, 0, z)] = grass;
            map[(x, 6, z)] = leaves;
        }
        map[(3, 0, 3)] = dirt;
        var spread = new GrassSpread();
        for (int second = 0; second < 1200 && map[(3, 0, 3)] == dirt; second++)
            spread.Update(1f, new System.Numerics.Vector3(0, 2, 0), (x, y, z) => map.GetValueOrDefault((x, y, z)),
                (x, y, z, id) => map[(x, y, z)] = id, dirt, grass);
        Assert.Equal(grass, map[(3, 0, 3)]);
    }
}
