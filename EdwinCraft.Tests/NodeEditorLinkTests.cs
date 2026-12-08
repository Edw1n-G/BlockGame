using System.Text;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;

namespace EdwinCraft.Tests;

public class NodeEditorLinkTests
{
    private static byte[] Block(byte counter, byte type, string tree)
    {
        var block = new byte[NodeEditorLink.SharedMemorySize];
        block[0] = counter;
        block[1] = type;
        Encoding.ASCII.GetBytes(tree).CopyTo(block, 2);
        return block;
    }

    [Fact]
    public void PollReturnsEachNewSelectedTreeOnce()
    {
        byte[]? shared = Block(4, NodeEditorLink.SelectedNodeMessage, "old");
        using var link = new NodeEditorLink(() => shared);
        Assert.Null(link.Poll()); // Present before the link existed: skipped like the native setup.

        shared = Block(5, NodeEditorLink.SelectedNodeMessage, "Ag@BBABA==");
        Assert.Equal("Ag@BBABA==", link.Poll());
        Assert.Null(link.Poll());

        shared = Block(6, 2, "import request"); // Other message types are not for the engine.
        Assert.Null(link.Poll());
        shared = null; // Editor closed.
        Assert.Null(link.Poll());
        shared = Block(7, NodeEditorLink.SelectedNodeMessage, "next");
        Assert.Equal("next", link.Poll());
    }

    [Fact]
    public void ReadPreviousReturnsTheExistingSelection()
    {
        byte[] shared = Block(1, NodeEditorLink.SelectedNodeMessage, "tree");
        using var link = new NodeEditorLink(() => shared, readPrevious: true);
        Assert.Equal("tree", link.Poll());
    }

    [Fact]
    public void NoiseCalculatorSwitchesTreesAndRejectsBadOnes()
    {
        using var calculator = new NoiseCalculator(new GameSettings());
        float before = calculator.GetNoiseValues(0, 0, 0, 1, 1, 1)[0];
        Assert.False(calculator.TrySetNodeTree("not a tree"));
        Assert.Equal(before, calculator.GetNoiseValues(0, 0, 0, 1, 1, 1)[0]);
        Assert.True(calculator.TrySetNodeTree("Ag@BBABA==")); // The checkerboard tree from the frame benchmarks.
        var after = calculator.GetNoiseValues(0, 0, 0, 4, 1, 1);
        Assert.Contains(after, v => v != before);
    }
}
