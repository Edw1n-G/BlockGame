using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;

namespace EdwinCraft.Tests;

/// <summary>The engine's own density of the graphs it is made for against FastNoise2, which defines it.</summary>
public class TerrainNoiseTests
{
    private const int Size = 18, Count = Size * Size * Size;

    // The one with the sea is part of the default one.
    private static readonly string[] Graphs = [TestHelpers.SeaWorld, GameSettings.DefaultWorldtype];

    // Start and step: around the player, deep down, at negative places and on far levels.
    public static TheoryData<int, int, int, int> Places => new()
    {
        { 0, 0, 0, 1 }, { 1000, 90, -2000, 1 }, { -333, -60, 77, 1 }, { 640, 32, -640, 2 }, { -4096, -64, 2048, 8 }, { 4080, 112, -16, 16 }, { -6000, -512, 5000, 64 },
        { 300, 200, -500, 1 }, { 2000, 400, 700, 4 }
    };

    [Theory]
    [MemberData(nameof(Places))]
    public void AgreesWithFastNoise(int x, int y, int z, int step)
    {
        foreach (string graph in Graphs)
        {
            float[] own = Fill(graph, x, y, z, step, DensityUse.Exact), native = new float[Count];
            using var node = FastNoise.FromEncodedNodeTree(graph)!;
            node.GenUniformGrid3D(native, x, y, z, Size, Size, Size, step, step, step, 1);
            // Where two points are equally near, FastNoise2 itself chooses another one with SSE or AVX2 than with AVX-512.
            int different = Enumerable.Range(0, Count).Count(i => !(MathF.Abs(native[i] - own[i]) <= 0.01f));
            Assert.InRange(different, 0, Count / 1000);
        }
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void WhatIsLeftOpenDoesNotMoveTheSurface(int x, int y, int z, int step)
    {
        foreach (string graph in Graphs)
            Compare(Fill(graph, x, y, z, step, DensityUse.Exact), Fill(graph, x, y, z, step, DensityUse.Surface), Fill(graph, x, y, z, step, DensityUse.Blocks));
    }

    /// <summary>Plants, caverns and buildings ask for single places and have to find the ground of the chunks.</summary>
    [Theory]
    [MemberData(nameof(Places))]
    public void SinglePlacesHaveTheDensityOfTheGrid(int x, int y, int z, int step)
    {
        foreach (string graph in Graphs)
        {
            float[] grid = Fill(graph, x, y, z, step, DensityUse.Exact), single = new float[Count];
            // In an order that jumps through the grid; 1009 and the count have no common divisor.
            int[] order = [.. Enumerable.Range(0, Count).Select(i => (int)(i * 1009L % Count))];
            foreach (int[] places in (int[][])[order, [.. order.Order()]])
            {
                float[] px = [.. places.Select(i => (float)(x + i % Size * step - 700))], py = [.. places.Select(i => (float)(y + i / Size % Size * step))],
                    pz = [.. places.Select(i => (float)(z + i / (Size * Size) * step + 900))];
                TerrainNoise.TryCreate(graph)!.Fill(single, px, py, pz, 700, -900, 1);
                for (int i = 0; i < Count; i++) Assert.Equal(grid[places[i]], single[i]);
            }
        }
    }

    /// <summary>
    /// Eight places in cell 1 of a value noise and then eight in cell -1, along each axis. Once the second eight got the
    /// corners of the first, as the numbers of the cells differ only in the sign.
    /// </summary>
    [Fact]
    public void OppositeCellsDoNotShareTheirCorners()
    {
        var field = new ValueField(1, 1, 1, 10, 0, -1, 1);
        for (int axis = 0; axis < 3; axis++)
        {
            float[][] places = [new float[16], new float[16], new float[16]];
            foreach (float[] a in places) Array.Fill(a, 13f);
            for (int i = 8; i < 16; i++) places[axis][i] = -7;
            float[] both = new float[16], second = new float[8];
            field.Fill(places[0], places[1], places[2], 16, 1, both);
            field.Fill(places[0][8..], places[1][8..], places[2][8..], 8, 1, second);
            Assert.Equal(second, both[8..]);
        }
    }

    private static void Compare(float[] exact, float[] surface, float[] blocks)
    {
        for (int i = 0; i < Count; i++)
        {
            Assert.Equal(exact[i] < 0, surface[i] < 0);
            Assert.Equal(exact[i] < 0, blocks[i] < 0);
            if (i % Size == 0 || exact[i] < 0 == exact[i - 1] < 0) continue;
            Assert.Equal(exact[i], surface[i]);
            Assert.Equal(exact[i - 1], surface[i - 1]);
        }
    }

    [Fact]
    public void LeavesOtherGraphsToFastNoise() => Assert.Null(TerrainNoise.TryCreate("not a graph"));

    // The same graph without the text's own shortening, so that single numbers can be changed like the Node Editor does.
    private const string Plain =
        "HAkMAAAApkEJFgIECKabRDsbAAAAPwQKBhDsUTi+GI/C9T0UAhYCFwkNCQgAAADwQAQD4XoUPwt7FC4/BAOPwnW8BAocCS4AAQAAAAklCQsAAAAlRBCPwvU9" +
        "GGZmJsAgAgAAADgCAAAACiQIzczMPgkJAAAAPkIQH4XrPhjNzEw/DBIkCM3MzD4JCQAAADBCCAEAAAAQzczMvhgAAAA/JAL/CwAL7FE4PgwLAACAPwQ=";
    private const int PlateauSize = 4, RoughnessFactor = 62, ShiftSize = 115, Smoothness = 171;

    [Theory]
    [InlineData(RoughnessFactor, -0.05f, true)]
    [InlineData(PlateauSize, 40, true)]
    [InlineData(PlateauSize, 0.2f, true)]
    [InlineData(ShiftSize, 0.05f, true)]
    [InlineData(PlateauSize, -20, false)]
    [InlineData(ShiftSize, 0, false)]
    [InlineData(ShiftSize, -47.5f, false)]
    [InlineData(Smoothness, 0, false)]
    public void LiveEditsOfNumbersGiveWhatFastNoiseGives(int at, float number, bool ownNoise)
    {
        byte[] bytes = Convert.FromBase64String(Plain);
        BitConverter.GetBytes(number).CopyTo(bytes, at);
        string tree = Convert.ToBase64String(bytes);
        Assert.Equal(ownNoise, TerrainNoise.TryCreate(tree) != null);

        using var calculator = new NoiseCalculator(new GameSettings { Seed = 1 });
        Assert.True(calculator.TrySetNodeTree(tree));
        using var node = FastNoise.FromEncodedNodeTree(tree)!;
        foreach (int step in (int[])[1, 16])
        {
            var native = new float[Count];
            node.GenUniformGrid3D(native, -40, 0, 70, Size, Size, Size, step, step, step, 1);
            float[] own = calculator.GetNoiseValues(-40, 0, 70, Size, Size, Size, step);
            int different = Enumerable.Range(0, Count).Count(i => !(MathF.Abs(native[i] - own[i]) <= 0.01f) && !(float.IsNaN(native[i]) && float.IsNaN(own[i])));
            Assert.InRange(different, 0, Count / 1000);
        }
    }

    /// <summary>Falling back to FastNoise2 is only for other graphs: these fit on every level.</summary>
    [Fact]
    public void ItsGraphsFitOnEveryLevel()
    {
        foreach (string graph in Graphs)
        for (int step = 1; step <= 256; step *= 2) Assert.True(TerrainNoise.TryCreate(graph)!.Fits(new(0, 0, 0, Size + 1, Size + 1, Size + 1, step)));
    }

    private static float[] Fill(string graph, int x, int y, int z, int step, DensityUse use)
    {
        var field = new float[Count];
        TerrainNoise.TryCreate(graph)!.Fill(field, new(x, y, z, Size, Size, Size, step), 1, use);
        return field;
    }
}
