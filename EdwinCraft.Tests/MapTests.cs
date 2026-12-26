using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Cartography;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Tests;

public sealed class MapTests : IDisposable
{
    private const ushort Grass = 1, Stone = 2, Water = 3, Glass = 4, InkPot = 10, GreenPot = 11, GreyPot = 12, BluePot = 13;
    private const int Green = 1, Grey = 2, Blue = 3;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("map-");

    public void Dispose() => _folder.Delete(recursive: true);

    private static MapPaint Pot(ushort item, string name) => new(item, name, new UiColor((byte)(item * 10), 0, 0));

    private static MapPaints Paints(params MapPaint[] paints) => new(20, new UiColor(200, 200, 200), [Pot(InkPot, "ink"), .. paints], [0, Green, Grey, Blue, 0]);

    private static readonly MapPaints Usual = Paints(Pot(GreenPot, "green"), Pot(GreyPot, "grey"), Pot(BluePot, "blue"));

    private static MapPainter Painter(PaintedMap? map = null) => new(map ?? new PaintedMap(), Usual, new int[4]);

    private static Inventory Carrying(params (ushort Item, int Count)[] items)
    {
        var inventory = Inventory.ForPlayer();
        foreach (var (item, count) in items) inventory.Add(item, count);
        return inventory;
    }

    private static Dictionary<(int, int), MapLand> Look(Func<int, int, int, ushort?> blockAt, int y = 10, params MapTree[] trees) =>
        new MapSurvey(Usual, id => id == Water, blockAt, Green).Look(0, y, 0, trees).ToDictionary(cell => (cell.X, cell.Z), cell => cell.Land);

    private static ushort Flat(int y) => y < 5 ? Grass : (ushort)0;

    // ---- What the player sees

    [Fact]
    public void TheHighestBlockWithAPaintIsShown()
    {
        var cells = Look((x, y, z) => y == 5 && x < 0 ? Glass : y == 5 ? Stone : Flat(y));
        Assert.Equal(Green, cells[(-5, 0)].Paint);
        Assert.Equal(Grey, cells[(5, 0)].Paint);
        Assert.Equal(MapSurvey.Cells, cells.Count);
    }

    [Fact]
    public void WhatIsNotLoadedStaysUnknown()
    {
        // A chunk without data above ground that is loaded: what lies below must not pass for the surface.
        var cells = Look((x, y, z) => x >= 16 && y is >= 0 and < 16 ? null : Flat(y));
        Assert.Contains((7, 0), cells.Keys);
        Assert.DoesNotContain((8, 0), cells.Keys);
    }

    [Fact]
    public void NothingIsDrawnUnderARoof()
    {
        Assert.Empty(Look((x, y, z) => y is < 5 or 30 ? Stone : (ushort)0));
        Assert.NotEmpty(Look((x, y, z) => y == 30 ? Glass : Flat(y)));
    }

    [Fact]
    public void AHighHillIsSeenFromAbove()
    {
        // Its foot at the height of the eyes is stone, its top grass.
        var cells = Look((x, y, z) => x >= 10 ? y < 60 ? Stone : y == 60 ? Grass : (ushort)0 : Flat(y));
        Assert.Equal(Green, cells[(8, 0)].Paint);
    }

    [Fact]
    public void CoastsAndContoursGetALineOnTheHigherSide()
    {
        var cells = Look((x, y, z) => y < 5 ? x < -20 ? Water : Grass : x >= 20 && y < 9 ? Grass : (ushort)0);
        Assert.True(cells[(-10, 0)].Line);
        Assert.False(cells[(-11, 0)].Line);
        Assert.False(cells[(0, 0)].Line);
        Assert.False(cells[(9, 0)].Line);
        Assert.True(cells[(10, 0)].Line);
    }

    [Fact]
    public void SlopesAreLitFromTheNorth()
    {
        Assert.Equal(MapRelief.Lit, Look((x, y, z) => y <= z / 2 ? Grass : (ushort)0)[(0, 5)].Relief);
        Assert.Equal(MapRelief.Shaded, Look((x, y, z) => y <= -z / 2 ? Grass : (ushort)0)[(0, 5)].Relief);
    }

    [Fact]
    public void TreesArePaintedLikeLeaves()
    {
        var cells = Look((x, y, z) => y < 5 ? Stone : (ushort)0, 10, new MapTree(20, 20, 4));
        Assert.Equal(Green, cells[(10, 10)].Paint);
        Assert.Equal(Green, cells[(11, 10)].Paint);
        Assert.Equal(Grey, cells[(14, 10)].Paint);
    }

    // ---- Ink and paint

    private static readonly SurveyedCell[] Meadow = [.. Enumerable.Range(0, 100).Select(x => new SurveyedCell(x, 0, new MapLand(Green, MapRelief.Flat, false)))];

    [Fact]
    public void WithoutInkNothingNewIsDrawn_WithoutItsPaintLandStaysASketch()
    {
        var painter = Painter();
        Assert.False(painter.Sketch(Meadow, Carrying((GreenPot, 1))));
        Assert.True(painter.Map.Land(5, 0).IsBlank);

        Assert.True(painter.Sketch(Meadow, Carrying((InkPot, 1), (GreyPot, 1))));
        Assert.False(painter.Map.Land(5, 0).Colored);
        Assert.Equal(Green, painter.Map.Land(5, 0).Paint);

        // Coming by again with the paint; what is sketched needs no more ink.
        Assert.True(painter.Sketch(Meadow, Carrying((GreenPot, 1))));
        Assert.True(painter.Map.Land(5, 0).Colored);
    }

    [Fact]
    public void APotLastsForItsCellsAndIsThenGone()
    {
        var painter = new MapPainter(new PaintedMap(), Usual, [MapPainter.CellsPerPot - 50, 0, 0, 0]);
        var carried = Carrying((InkPot, 1), (GreenPot, 1));
        Assert.Equal(50f / MapPainter.CellsPerPot, painter.Left(MapPaints.Ink, carried), 4);
        Assert.False(painter.Sketch(Meadow, carried));
        Assert.Equal(0, carried.Count(InkPot));
        Assert.Equal(0, painter.Left(MapPaints.Ink, carried));
        Assert.False(painter.Map.Land(49, 0).IsBlank);
        Assert.True(painter.Map.Land(50, 0).IsBlank);
        Assert.Equal(50, painter.Used[Green]);
    }

    [Fact]
    public void WhatIsDrawnAlreadyCostsNothing()
    {
        var painter = Painter();
        var carried = Carrying((InkPot, 1), (GreenPot, 1));
        painter.Sketch(Meadow, carried);
        painter.Sketch(Meadow, carried);
        Assert.Equal([100, 100, 0, 0], painter.Used);
        // Someone built there: only the new color is needed.
        painter.Sketch([new(3, 0, new MapLand(Grey, MapRelief.Flat, false))], carried);
        Assert.False(painter.Map.Land(3, 0).Colored);
        Assert.Equal([100, 100, 0, 0], painter.Used);
    }

    [Fact]
    public void AFlyingPlayerNeedsNoPots()
    {
        var painter = Painter();
        Assert.True(painter.Sketch(Meadow, null));
        Assert.True(painter.Map.Land(5, 0).Colored);
        Assert.Equal([0, 0, 0, 0], painter.Used);
    }

    [Fact]
    public void AStrokeByHandLeavesNoGapsAndCanBeRubbedOut()
    {
        var painter = Painter();
        painter.Sketch(Meadow, null);
        var carried = Carrying((BluePot, 1));
        Assert.True(painter.Stroke((0, 0), (10, 5), 1, Blue, carried));
        Assert.Equal(11, painter.Used[Blue]);
        Assert.All(Enumerable.Range(0, 11), x => Assert.Contains(Enumerable.Range(0, 6), z => painter.Map.Drawn(x, z) == Blue));
        Assert.False(painter.Stroke((0, 0), (10, 5), 1, Grey, carried));
        Assert.Equal(Blue, painter.Map.Drawn(0, 0));

        Assert.True(painter.Stroke((0, 0), (10, 5), 4, null, carried));
        Assert.Null(painter.Map.Drawn(0, 0));
        Assert.True(painter.Map.Land(0, 0).Colored); // The land below is still there.
    }

    // ---- Saving

    [Fact]
    public void ADrawingIsSavedByTheNamesOfItsPaints()
    {
        string path = Path.Combine(_folder.FullName, PaintedMap.FileName);
        var map = new PaintedMap { DrawsItself = false };
        map.SetLand(-70, 200, new MapLand(Green, MapRelief.Lit, true, colored: true));
        map.SetLand(0, 0, new MapLand(Blue, MapRelief.Flat, false, colored: true));
        map.Draw(-1, -1, Grey);
        map.Draw(1, 1, MapPaints.Ink);
        map.Save(path, Usual, [7, 8, 9, 10]);

        var (same, used) = PaintedMap.Load(path, Usual);
        Assert.False(same.DrawsItself);
        Assert.Equal(map.Land(-70, 200), same.Land(-70, 200));
        Assert.Equal(Grey, same.Drawn(-1, -1));
        Assert.Equal([7, 8, 9, 10], used);

        // Another order, and without the blue.
        var (other, left) = PaintedMap.Load(path, Paints(Pot(GreyPot, "grey"), Pot(GreenPot, "green")));
        Assert.Equal(new MapLand(2, MapRelief.Lit, true, colored: true), other.Land(-70, 200));
        Assert.True(other.Land(0, 0).IsBlank);
        Assert.Equal(1, other.Drawn(-1, -1));
        Assert.Equal(MapPaints.Ink, other.Drawn(1, 1));
        Assert.Equal([7, 9, 8], left);
    }

    [Fact]
    public void WithoutAFileTheMapIsBlank_AndABrokenOneIsTold()
    {
        string path = Path.Combine(_folder.FullName, PaintedMap.FileName);
        Assert.True(PaintedMap.Load(path, Usual).Map.DrawsItself);
        File.WriteAllBytes(path, [1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Throws<InvalidDataException>(() => PaintedMap.Load(path, Usual));
    }

    // ---- The picture

    [Fact]
    public void ThePictureShowsTheHandAboveTheLandAbovePaper()
    {
        var map = new PaintedMap();
        map.SetLand(1, 0, new MapLand(Green, MapRelief.Flat, false, colored: true));
        map.SetLand(2, 0, new MapLand(Green, MapRelief.Flat, false, colored: true));
        map.Draw(2, 0, MapPaints.Ink);
        var red = MapPicture.Paint(map, Usual, 0, 0, 3, 1).Where((_, i) => i % 4 == 0).ToArray();
        Assert.InRange(red[0], 185, 215);  // Paper: 200
        Assert.InRange(red[1], 105, 135);  // Green: 110 and a little paper
        Assert.InRange(red[2], 90, 112);   // Ink: 100
    }

    // ---- The shipped file

    [Fact]
    public void TheGameHasAPaintForEveryGroundOfItsBiomes()
    {
        var registry = new BlockRegistry();
        registry.InitializeHeadless();
        var paints = MapPaints.Load(registry)!;
        Assert.Equal(8, paints.All.Count);
        Assert.NotEqual(0, paints.Map);
        var grounds = EdwinCraft.Core.Terrain.Generation.BiomeSurfaceDefinition.Shipped
            .SelectMany(surface => surface.Layers.Select(layer => layer.Block).Append(surface.Top).Append(surface.Patch).Append(surface.Under)).Where(block => block != "").ToHashSet();
        Assert.All(grounds, block => Assert.True(paints.Of(registry.GetBlockId(block)) != 0, block));
        foreach (string role in new[] { BlockRoles.Dirt, BlockRoles.Grass, BlockRoles.Stone, BlockRoles.Snow, BlockRoles.Sand, BlockRoles.Leaves, BlockRoles.Water, BlockRoles.Lava, BlockRoles.Path, BlockRoles.Field })
            Assert.True(paints.Of(registry.GetRoleBlock(role)) != 0, role);
        // Slabs and stairs count as what they are made of.
        int tiles = paints.Of(registry.GetBlockId("core:roof_tiles"));
        for (ushort id = 1; id < registry.BlockCount; id++)
            if (registry.GetBlockName(id)!.StartsWith("core:roof_tiles")) Assert.Equal(tiles, paints.Of(id));
    }
}
