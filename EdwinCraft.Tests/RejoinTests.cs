using EdwinCraft.Networking;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

public class RejoinTests
{
    [Theory]
    [InlineData(null, true)]
    [InlineData(GoodbyeReason.Stopping, true)]
    [InlineData(GoodbyeReason.TooSlow, true)]
    [InlineData(GoodbyeReason.SentAway, false)]
    [InlineData(GoodbyeReason.JoinedElsewhere, false)]
    public void OnlyAnUnwantedEndIsTriedAgain(GoodbyeReason? goodbye, bool again) =>
        Assert.Equal(again, new LostConnection("a", goodbye).MayRejoin);

    [Fact]
    public void TriesComeWithPauses_AndEndAfterAWhile()
    {
        var rejoin = new Rejoin(100);
        Assert.False(rejoin.Due(100));
        Assert.True(rejoin.Due(103));
        rejoin.Failed(113); // A try takes its time too.
        Assert.False(rejoin.Due(115));
        Assert.True(rejoin.Due(116));
        Assert.False(rejoin.GivenUp(399));
        Assert.True(rejoin.GivenUp(401));
        Assert.False(rejoin.Due(401));
    }
}
