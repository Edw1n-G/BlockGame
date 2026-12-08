using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Generation.Noise;
using EdwinCraft.Terrain.NodeEditor;

namespace EdwinCraft.Tests;

// Uses the real shared memory block of the bundled NodeEditorIpc library, so the tests in here run one at a time.
[Collection(nameof(NodeEditorLinkTests))]
[CollectionDefinition(nameof(NodeEditorLinkTests), DisableParallelization = true)]
public class NodeEditorLinkTests
{
    [Fact]
    public void PollReturnsEachTreeTheEditorSelectsOnce()
    {
        using var editor = NodeEditorLink.TryCreate();
        Assert.NotNull(editor);
        Assert.True(editor.SendSelectedNode("old"));
        using var game = NodeEditorLink.TryCreate();
        Assert.NotNull(game);
        Assert.Null(game.Poll()); // Published before the link existed: skipped.

        Assert.True(editor.SendSelectedNode("Ag@BBABA=="));
        Assert.Equal("Ag@BBABA==", game.Poll());
        Assert.Null(game.Poll());
    }

    [Fact]
    public void ReadPreviousReturnsTheExistingSelection()
    {
        using var editor = NodeEditorLink.TryCreate();
        Assert.True(editor!.SendSelectedNode("tree"));
        using var game = NodeEditorLink.TryCreate(readPrevious: true);
        Assert.Equal("tree", game!.Poll());
    }

    [Fact]
    public void ImportRequestsAreForTheEditorNotTheGame()
    {
        using var game = NodeEditorLink.TryCreate();
        using var other = NodeEditorLink.TryCreate();
        Assert.True(game!.SendImportRequest("Ag@BBABA=="));
        Assert.Null(game.Poll()); // Own message.
        Assert.Null(other!.Poll()); // An import request is not a selected tree.
        Assert.False(game.SendImportRequest(""));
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

    [Fact]
    public void CurrentNodeTreeFollowsLiveTrees()
    {
        var settings = new GameSettings();
        using var calculator = new NoiseCalculator(settings);
        Assert.Equal(settings.Worldtype, calculator.CurrentNodeTree);
        Assert.False(calculator.TrySetNodeTree("not a tree"));
        Assert.Equal(settings.Worldtype, calculator.CurrentNodeTree);
        Assert.True(calculator.TrySetNodeTree("Ag@BBABA=="));
        Assert.Equal("Ag@BBABA==", calculator.CurrentNodeTree);
    }
}
