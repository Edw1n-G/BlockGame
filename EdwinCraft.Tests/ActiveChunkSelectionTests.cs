using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Selection;

namespace EdwinCraft.Tests;

/// <summary>Moving the selection without threads, a player or an engine.</summary>
public class ActiveChunkSelectionTests
{
    private static readonly ChunkCoord Start = new(0, 0, 0, 0), Next = new(1, 0, 0, 0);
    private static readonly Func<bool> Never = () => false;

    private static void AssertLoaded(TestChunkLoader loader, ActiveChunkSelection selection, ChunkCoord center)
    {
        var expected = SelectionReference.Calculate(center, 2, 1);
        Assert.True(loader.Chunks.ToHashSet().SetEquals(expected));
        Assert.True(selection.Snapshot().ToHashSet().SetEquals(expected));
    }

    [Fact]
    public void AMoveRequestsOnlyWhatIsNewAndUnloadsWhatIsLeftBehind()
    {
        using var loader = new TestChunkLoader();
        var selection = new ActiveChunkSelection(loader);
        Assert.True(selection.TryMove(Start, 2, 1, Never));
        AssertLoaded(loader, selection, Start);

        int before = loader.Requests;
        Assert.True(selection.TryMove(Next, 2, 1, Never));
        AssertLoaded(loader, selection, Next);
        int entering = SelectionReference.Calculate(Next, 2, 1).Except(SelectionReference.Calculate(Start, 2, 1)).Count();
        Assert.Equal(entering, loader.Requests - before);

        Assert.True(selection.TryMove(Next, 2, 1, Never));
        Assert.Equal(before + entering, loader.Requests);
    }

    [Fact]
    public void ASupersededMoveLeavesTheLastSelection()
    {
        using var loader = new TestChunkLoader();
        var selection = new ActiveChunkSelection(loader);
        Assert.True(selection.TryMove(Start, 2, 1, Never));

        bool superseded = false;
        int before = loader.Requests;
        loader.Requested = number => superseded = number == before + 2;
        Assert.False(selection.TryMove(Next, 2, 1, () => superseded));
        Assert.Equal(before + 2, loader.Requests);
        AssertLoaded(loader, selection, Start);

        loader.Requested = null;
        Assert.True(selection.TryMove(Next, 2, 1, Never));
        AssertLoaded(loader, selection, Next);
    }

    [Fact]
    public void AFailedRequestLeavesTheLastSelection()
    {
        int first = SelectionReference.Calculate(Start, 2, 1).Count;
        using var loader = new TestChunkLoader { FailingRequest = first + 2 };
        var selection = new ActiveChunkSelection(loader);
        Assert.True(selection.TryMove(Start, 2, 1, Never));

        Assert.Throws<InvalidOperationException>(() => selection.TryMove(Next, 2, 1, Never));
        AssertLoaded(loader, selection, Start);

        Assert.True(selection.TryMove(Next, 2, 1, Never));
        AssertLoaded(loader, selection, Next);
    }

    [Fact]
    public void ClearingDuringAMoveLeavesNothingAndTheNextMoveStartsOver()
    {
        using var loader = new TestChunkLoader();
        var selection = new ActiveChunkSelection(loader);
        bool superseded = false;
        loader.Requested = number =>
        {
            if (number != 3) return;
            superseded = true;
            selection.Clear();
        };
        Assert.False(selection.TryMove(Start, 2, 1, () => superseded));
        Assert.Empty(loader.Chunks);
        Assert.Empty(selection.Snapshot());

        Assert.True(selection.TryMove(Start, 2, 1, Never));
        AssertLoaded(loader, selection, Start);
    }
}
