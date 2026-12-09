using EdwinCraft.Graphics.Chunks;

namespace EdwinCraft.Tests;

public class StagingRingTests
{
    private static bool Signaled(nint fence) => true;

    [Fact]
    public void ReservationsAreAlignedAndContiguous()
    {
        var ring = new StagingRing(256);
        Assert.Equal(0, ring.TryReserve(40));
        Assert.Equal(48, ring.TryReserve(16));
        Assert.Equal(64, ring.InUse);
    }

    [Fact]
    public void FullRingRefusesUntilFencedSpaceIsReclaimed()
    {
        var ring = new StagingRing(256);
        Assert.Equal(0, ring.TryReserve(128));
        ring.Submit(1);
        Assert.Equal(128, ring.TryReserve(128));
        ring.Submit(2);
        Assert.False(ring.CanReserve(16));
        Assert.Equal(-1, ring.TryReserve(16));

        var deleted = new List<nint>();
        // The GPU has passed only the first fence: its 128 bytes return, in order.
        ring.Reclaim(f => f == 1, deleted);
        Assert.Equal([1], deleted);
        Assert.Equal(0, ring.TryReserve(128));
        Assert.Equal(-1, ring.TryReserve(16));
    }

    [Fact]
    public void ReservationSkipsTheRingTailInsteadOfWrapping()
    {
        var ring = new StagingRing(256);
        Assert.Equal(0, ring.TryReserve(192));
        ring.Submit(1);
        ring.Reclaim(Signaled, new List<nint>());
        // 64 bytes remain at the end, too few for 96: the reservation starts at 0 and the tail counts as used.
        Assert.Equal(0, ring.TryReserve(96));
        Assert.Equal(64 + 96, ring.InUse);
        Assert.Equal(96, ring.TryReserve(96));
        Assert.Equal(-1, ring.TryReserve(16));
    }

    [Fact]
    public void UnfencedReservationsAreNeverReclaimed()
    {
        var ring = new StagingRing(64);
        ring.TryReserve(64);
        Assert.True(ring.HasUnfenced);
        ring.Reclaim(Signaled, new List<nint>());
        Assert.Equal(-1, ring.TryReserve(16));
        ring.Submit(7);
        Assert.False(ring.HasUnfenced);
        var deleted = new List<nint>();
        ring.Reclaim(Signaled, deleted);
        Assert.Equal([7], deleted);
        Assert.Equal(0, ring.TryReserve(64));
    }

    [Fact]
    public void OversizedOrEmptyReservationsThrow()
    {
        var ring = new StagingRing(64);
        Assert.Throws<ArgumentOutOfRangeException>(() => ring.TryReserve(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ring.TryReserve(65));
    }
}
