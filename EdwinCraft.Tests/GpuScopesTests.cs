using EdwinCraft.Diagnostics;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Tests;

public sealed class GpuScopesTests
{
    private readonly Stamps _stamps = new();
    private readonly List<(string Path, long Nanoseconds)> _reported = [];
    private int _frames, _made;

    private GpuScopes Create() => new(() => { _made++; return _stamps; }, (path, time) => _reported.Add((path, time)), () => _frames++);

    [Fact]
    public void ReportsNestedPartsOnceTheirFrameIsDone()
    {
        using var scopes = Create();
        Draw(scopes);
        scopes.BeginFrame("Frame", wanted: true);
        scopes.EndFrame();
        Assert.Empty(_reported);
        scopes.BeginFrame("Frame", wanted: true);
        Assert.Equal([("Frame/Terrain/Cull", 2), ("Frame/Terrain", 5), ("Frame", 6)], _reported);
        Assert.Equal(1, _frames);
    }

    [Fact]
    public void MakesNoStampsUntilSomebodyListensAndNoneAfterwards()
    {
        using var scopes = Create();
        Draw(scopes, wanted: false);
        Assert.Equal(0, _made);
        Draw(scopes);
        int before = _stamps.Count;
        for (int i = 0; i < 4; i++) Draw(scopes, wanted: false);
        Assert.Equal(before, _stamps.Count);
        // What was measured before still arrives, once.
        Assert.Equal(1, _frames);
    }

    [Fact]
    public void LeavesOutPartsBeyondTheMostAndKeepsTheOthersRight()
    {
        using var scopes = Create();
        scopes.BeginFrame("Frame", wanted: true);
        for (int i = 0; i < GpuScopes.Most + 5; i++)
            using (scopes.Begin("Part")) _stamps.Time++;
        scopes.EndFrame();
        for (int i = 0; i < Gpu.FramesInFlight; i++) scopes.BeginFrame("Frame", wanted: false);
        Assert.Equal(GpuScopes.Most, _reported.Count);
        Assert.Equal(("Frame", GpuScopes.Most + 5L), _reported[^1]);
    }

    private void Draw(GpuScopes scopes, bool wanted = true)
    {
        scopes.BeginFrame("Frame", wanted);
        using (scopes.Begin("Terrain"))
        {
            using (scopes.Begin("Cull")) _stamps.Time += 2;
            _stamps.Time += 3;
        }
        _stamps.Time += 1;
        scopes.EndFrame();
    }

    /// <summary>A card whose clock the test moves, in nanoseconds.</summary>
    private sealed class Stamps : ITimeStamps
    {
        private readonly Dictionary<uint, (int Time, int Frame)> _written = [];
        private int _frame;
        public int Time, Count;
        public bool Supported => true;
        public void BeginFrame() => _frame++;
        public void Reset(uint first, uint count)
        {
            for (uint slot = first; slot < first + count; slot++) _written.Remove(slot);
        }
        public void Stamp(uint slot)
        {
            Assert.InRange(slot, 0u, GpuScopes.Slots - 1);
            Count++;
            _written.Add(slot, (Time, _frame)); // Throws when the slot was not reset.
        }
        public bool Finished(uint slot) => _written[slot].Frame <= _frame - Gpu.FramesInFlight;
        public ulong Nanoseconds(uint slot)
        {
            Assert.True(Finished(slot) && Finished(slot + 1));
            return (ulong)(_written[slot + 1].Time - _written[slot].Time);
        }
        public void Dispose() { }
    }
}
