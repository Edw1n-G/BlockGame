using System.Numerics;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class ChunkBorderTests
{
    [Theory]
    [InlineData(0f, 100f, 0f, 0f, 96f, 0f)]
    [InlineData(15.9f, 16f, 31.99f, 0f, 16f, 16f)]
    [InlineData(-0.1f, -16f, -16.5f, -16f, -16f, -32f)]
    public void ChunkCornerIsTheLowCornerOfTheChunkHoldingThePosition(float x, float y, float z, float cx, float cy, float cz) =>
        Assert.Equal(new Vector3(cx, cy, cz), Renderer.ChunkCorner(new Vector3(x, y, z)));
}
