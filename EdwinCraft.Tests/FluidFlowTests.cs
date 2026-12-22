using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Rules;
using System.Numerics;

namespace EdwinCraft.Tests;

/// <summary>Water and lava running into gaps. The test world is two chunks of stone floor (y 0) under air.</summary>
public class FluidFlowTests : EngineTestBase
{
    private const int Size = Core.Terrain.ChunkData.ChunkSize;
    private ushort Water => Session.BlockRegistry.GetRoleBlock(BlockRoles.Water);
    private ushort Lava => Session.BlockRegistry.GetRoleBlock(BlockRoles.Lava);
    private readonly List<ushort> _changes = [];

    public FluidFlowTests()
    {
        AddChunk(new ChunkCoord(0, 0, 0, 0));
        AddChunk(new ChunkCoord(1, 0, 0, 0));
        Fill(0, 2 * Size - 1, 0, 0, 0, Size - 1, Stone);
        Session.Rules.Changed += (_, _, _, id) => _changes.Add(id);
    }

    private void Fill(int x0, int x1, int y0, int y1, int z0, int z1, ushort id)
    {
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
        for (int z = z0; z <= z1; z++) Session.World.SetBlock(x, y, z, id);
    }

    private ushort At(int x, int y, int z) => Session.World.GetBlockAt(x, y, z);

    private int Count(ushort id)
    {
        int n = 0;
        for (int x = 0; x < 2 * Size; x++)
        for (int y = 0; y < Size; y++)
        for (int z = 0; z < Size; z++)
            if (At(x, y, z) == id) n++;
        return n;
    }

    private void Run(double seconds)
    {
        for (int i = 0; i < seconds * 60; i++) Session.Rules.Tick(1 / 60.0, Vector3.Zero);
    }

    // A sea of 4 x 4 x 16 cells behind a dam at x 4.
    private void Sea(ushort fluid)
    {
        Fill(0, 3, 1, 4, 0, Size - 1, fluid);
        Fill(4, 4, 1, 4, 0, Size - 1, Stone);
    }

    [Fact]
    public void NothingFlowsUntilABlockChanges()
    {
        Sea(Water);
        Fill(4, 4, 4, 4, 8, 8, 0); // An old gap, not made by the rules.
        int before = Count(Water);
        Run(5);
        Assert.Equal(before, Count(Water));
    }

    [Fact]
    public void HoleInTheDam_FloodsTheFloorUpToTheRange()
    {
        Sea(Water);
        int sea = Count(Water);
        Session.Rules.Break(4, 1, 8);
        Assert.Equal(0, At(4, 1, 8)); // Not at once.
        Run(0.25);
        Assert.Equal(Water, At(4, 1, 8));
        Run(20);
        Assert.Equal(Water, At(11, 1, 8));
        Assert.Equal(0, At(12, 1, 8));
        Assert.Equal(0, At(5, 2, 8)); // One layer, never higher.
        Assert.True(Count(Water) < sea + FluidFlow.EndlessCells);
        Assert.Contains(Water, _changes);
    }

    [Fact]
    public void Shaft_FillsBelowTheOpening_AndRangeIsNotRenewedByFalling()
    {
        Fill(0, 2 * Size - 1, 0, 8, 0, Size - 1, Stone);
        Fill(0, 3, 5, 8, 0, Size - 1, Water);
        Fill(6, 6, 1, 8, 8, 8, 0); // Dry shaft with a tunnel at its foot.
        Fill(7, 20, 1, 1, 8, 8, 0);
        Fill(5, 5, 8, 8, 8, 8, 0);
        Session.Rules.Break(4, 8, 8);
        Run(20);
        for (int y = 1; y <= 8; y++) Assert.Equal(Water, At(6, y, 8));
        // Two steps to the shaft, so five are left at its foot.
        Assert.Equal(Water, At(11, 1, 8));
        Assert.Equal(0, At(12, 1, 8));
    }

    [Fact]
    public void Channel_CanBeDugAnyLength()
    {
        Fill(0, 2 * Size - 1, 0, 4, 0, Size - 1, Stone);
        Fill(0, 3, 1, 4, 0, Size - 1, Water);
        for (int x = 4; x < 2 * Size; x++)
        {
            Session.Rules.Break(x, 4, 8);
            Run(0.3);
            Assert.Equal(Water, At(x, 4, 8));
        }
    }

    [Fact]
    public void Pond_DrainsThroughAHole_AndKeepsItsAmount()
    {
        Fill(8, 14, 3, 5, 4, 10, Stone);
        Fill(9, 13, 4, 5, 5, 9, Water); // 50 cells, in a stone bowl on the ground...
        Fill(11, 11, 1, 2, 7, 7, Stone);
        Fill(8, 14, 3, 3, 4, 10, Stone);
        Session.Rules.Break(11, 3, 7);
        Run(30);
        Assert.Equal(50, Count(Water));
        Assert.Equal(Water, At(11, 3, 7));
        Assert.Equal(1, Enumerable.Range(9, 5).Sum(x => Enumerable.Range(5, 5).Count(z => At(x, 5, z) == 0)));
    }

    [Fact]
    public void Puddle_IsNoSpring_SoItCanBeClearedBlockByBlock()
    {
        Fill(5, 7, 1, 1, 5, 7, Water);
        Session.Rules.Place(5, 1, 5, Stone);
        Session.Rules.Break(5, 1, 5);
        Run(3);
        Assert.Equal(0, At(5, 1, 5));
        Assert.Equal(8, Count(Water));
    }

    [Fact]
    public void PlacedWater_FallsAsOneBlock_AndStaysOnTheGround()
    {
        Session.Rules.Place(8, 6, 8, Water);
        Run(3);
        Assert.Equal(1, Count(Water));
        Assert.Equal(Water, At(8, 1, 8));
    }

    [Fact]
    public void Lava_IsSlowerAndShorter()
    {
        Sea(Lava);
        Session.Rules.Break(4, 1, 8);
        Run(0.3);
        Assert.Equal(0, At(4, 1, 8));
        Run(20);
        Assert.Equal(Lava, At(7, 1, 8));
        Assert.Equal(0, At(8, 1, 8));
    }

    [Fact]
    public void WaterMeetingLava_TurnsToStone_AndLavaStays()
    {
        Sea(Water);
        Fill(8, 9, 1, 1, 0, Size - 1, Lava);
        Session.Rules.Break(4, 1, 8);
        Run(20);
        Assert.Equal(Water, At(6, 1, 8));
        Assert.Equal(Stone, At(7, 1, 8));
        Assert.Equal(2 * Size, Count(Lava));
    }

    [Fact]
    public void FlowStopsAtUnloadedChunks_AndStaysUnderTheServersEditLimit()
    {
        Sea(Water);
        Session.Rules.Break(4, 1, 1); // z 0 is the edge of the loaded chunks.
        _changes.Clear();
        Run(1);
        Assert.InRange(_changes.Count, 5, FluidFlow.ChangesPerSecond + 4);
        Run(20);
        Assert.Equal(Water, At(5, 1, 0));
        Assert.Equal(0, At(5, 1, -1));
    }
}
