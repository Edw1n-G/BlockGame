using EdwinCraft.Core.Common;

namespace EdwinCraft.Tests;

public class FreeRangesTests
{
    [Fact]
    public void PiecesNeverOverlapAndJoinAgain()
    {
        const int units = 500;
        var free = new FreeRanges(units);
        var used = new bool[units];
        var live = new List<(int First, int Count)>();
        var random = new Random(3);
        for (int i = 0; i < 5000; i++)
        {
            if (live.Count > 0 && random.Next(2) == 0)
            {
                int at = random.Next(live.Count);
                var (first, count) = live[at];
                live.RemoveAt(at);
                used.AsSpan(first, count).Clear();
                free.Give(first, count);
            }
            else
            {
                int count = random.Next(1, 60), step = 1 << random.Next(4), first = free.Take(count, step);
                bool Fits(int start) => start + count <= units && !used.AsSpan(start, count).Contains(true);
                Assert.Equal(first >= 0, Enumerable.Range(0, units / step + 1).Any(s => Fits(s * step)));
                if (first < 0) continue;
                Assert.True(first % step == 0 && Fits(first));
                used.AsSpan(first, count).Fill(true);
                live.Add((first, count));
            }
            Assert.Equal(used.Count(u => !u), free.Count);
        }
        foreach (var (first, count) in live) free.Give(first, count);
        Assert.Equal((units, units), (free.Count, free.Longest));
    }
}
