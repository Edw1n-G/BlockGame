using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics;

namespace EdwinCraft.Tests;

public class TreeShadowTests
{
    [Fact]
    public void LeavesGoBehindTheWoodAndBothKeepTheirOrder()
    {
        ushort leaf = (ushort)Enumerable.Range(0, TreeTextures.LayerCount).First(TreeTextures.IsLeafLayer);
        // Triangles 0, 3 and 4 are leaves; each has three corners of its own.
        bool[] leaves = [true, false, false, true, true, false];
        var vertices = leaves.SelectMany(l => Enumerable.Repeat(new TreeVertex { Layer = l ? leaf : (ushort)0 }, 3)).ToArray();
        uint[] indices = [.. Enumerable.Range(0, vertices.Length).Select(i => (uint)i)];

        Assert.Equal(9, TreeRenderer.WoodFirst(vertices, indices));
        Assert.Equal([3, 4, 5, 6, 7, 8, 15, 16, 17, 0, 1, 2, 9, 10, 11, 12, 13, 14], indices.Select(i => (int)i));
    }
}
