using EdwinCraft.Core.Engine;

namespace EdwinCraft.Tests;

public class SpareMemoryTests
{
    [Fact]
    public void MemoryIsGivenBackOnceAfterMuchWasLoaded()
    {
        int given = 0;
        long allocated = SpareMemory.LoadedBytes;
        var spare = new SpareMemory(() => given++, () => allocated);
        for (int i = 0; i < 100; i++) spare.Update(0.1, busy: true);
        Assert.Equal(0, given);
        for (int i = 0; i < 100; i++) spare.Update(0.1, busy: false);
        Assert.Equal(1, given);
        // Walking on loads a little; only a lot is worth a pause again.
        allocated += SpareMemory.LoadedBytes - 1;
        for (int i = 0; i < 100; i++) spare.Update(0.1, busy: false);
        Assert.Equal(1, given);
        allocated++;
        for (int i = 0; i < 100; i++) spare.Update(0.1, busy: false);
        Assert.Equal(2, given);
    }

    [Fact]
    public void WhatWasGivenBackAtOnceDoesNotCountAgain()
    {
        int given = 0;
        long allocated = SpareMemory.LoadedBytes;
        var spare = new SpareMemory(() => given++, () => allocated);
        spare.GiveBack();
        Assert.Equal(1, given);
        for (int i = 0; i < 100; i++) spare.Update(0.1, busy: false);
        Assert.Equal(1, given);
    }
}
