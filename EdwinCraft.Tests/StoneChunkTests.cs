using EdwinCraft.Core.Terrain.Generation;

namespace EdwinCraft.Tests;

/// <summary>The shortcut for chunks that are stone throughout must agree with the block-by-block rules.</summary>
public class StoneChunkTests
{
    private const int Size = 18;

    // Densities that fall by one per block downwards: the surface is far above.
    private static float[] Deep(float top)
    {
        var field = new float[Size * (Size + 1) * Size];
        for (int z = 0; z < Size; z++) for (int y = 0; y <= Size; y++) for (int x = 0; x < Size; x++)
            field[x + y * Size + z * Size * (Size + 1)] = y - Size + top;
        return field;
    }

    [Theory]
    [InlineData(-100, 1, true)]
    [InlineData(-3.5f, 1, true)]   // the highest block is 4.5 below the surface
    [InlineData(-2.5f, 1, false)]  // 3.5: dirt
    [InlineData(-3.5f, 2, true)]
    [InlineData(0.5f, 1, false)]   // air above
    public void AFieldIsStoneWhenItsTopIsDeepEnough(float top, int step, bool expected) =>
        Assert.Equal(expected, TerrainGenerator.IsAllStone(Deep(top), Size, step));

    [Theory]
    [InlineData(0.1f)]
    [InlineData(0f)]
    [InlineData(float.NaN)]
    public void OneCellThatIsNotStoneIsFoundEverywhere(float value)
    {
        for (int i = 0; i < Size * (Size + 1) * Size; i++)
        {
            var field = Deep(-100);
            field[i] = value;
            Assert.False(TerrainGenerator.IsAllStone(field, Size, 1), $"index {i}");
        }
    }

    [Fact]
    public void ItAgreesWithTheRulePerBlock()
    {
        var random = new Random(3);
        int stone = 0;
        for (int round = 0; round < 400; round++)
        {
            var field = Deep(-3.5f - 3 * random.NextSingle());
            for (int n = 0; n < 3; n++) field[random.Next(field.Length)] += 4 * random.NextSingle() - 2;
            bool expected = true;
            for (int z = 0; z < Size; z++) for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++)
            {
                int i = x + y * Size + z * Size * (Size + 1);
                expected &= TerrainGenerator.IsSolid(field[i]) && TerrainGenerator.IsSolid(field[i + Size])
                    && !TerrainGenerator.IsNearSurface(field[i], field[i + Size], 1);
            }
            Assert.Equal(expected, TerrainGenerator.IsAllStone(field, Size, 1));
            if (expected) stone++;
        }
        Assert.InRange(stone, 40, 360); // both answers occur often
    }
}
