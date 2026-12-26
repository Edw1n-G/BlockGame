using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;

namespace EdwinCraft.Tests;

/// <summary>The engine's own density of the built-in world graph against FastNoise2, which defines it.</summary>
public class TerrainNoiseTests
{
    private const int Size = 18, Count = Size * Size * Size;

    // Start and step: around the player, deep down, at negative places and on far levels.
    public static TheoryData<int, int, int, int> Places => new()
    {
        { 0, 0, 0, 1 }, { 1000, 90, -2000, 1 }, { -333, -60, 77, 1 }, { 640, 32, -640, 2 }, { -4096, -64, 2048, 8 }, { 4080, 112, -16, 16 }, { -6000, -512, 5000, 64 }
    };

    [Theory]
    [MemberData(nameof(Places))]
    public void AgreesWithFastNoise(int x, int y, int z, int step)
    {
        float[] own = Fill(x, y, z, step, DensityUse.Exact), native = new float[Count];
        using var node = FastNoise.FromEncodedNodeTree(GameSettings.DefaultWorldtype)!;
        node.GenUniformGrid3D(native, x, y, z, Size, Size, Size, step, step, step, 1);
        // Where two points are equally near, FastNoise2 itself chooses another one with SSE or AVX2 than with AVX-512.
        int different = Enumerable.Range(0, Count).Count(i => !(MathF.Abs(native[i] - own[i]) <= 0.01f));
        Assert.InRange(different, 0, Count / 1000);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void WhatIsLeftOpenDoesNotMoveTheSurface(int x, int y, int z, int step)
    {
        float[] exact = Fill(x, y, z, step, DensityUse.Exact), surface = Fill(x, y, z, step, DensityUse.Surface), blocks = Fill(x, y, z, step, DensityUse.Blocks);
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

    private static float[] Fill(int x, int y, int z, int step, DensityUse use)
    {
        var field = new float[Count];
        TerrainNoise.TryCreate(GameSettings.DefaultWorldtype)!.Fill(field, new(x, y, z, Size, Size, Size, step), 1, use);
        return field;
    }
}
