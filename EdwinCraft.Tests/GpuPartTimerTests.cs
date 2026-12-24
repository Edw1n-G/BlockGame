using EdwinCraft.Diagnostics;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Tests;

public sealed class GpuPartTimerTests
{
    private readonly Stamps _stamps = new();
    private double _now;

    [Fact]
    public void ShowsTheAverageOfASecondAndNothingForAPartThatWasNotDrawn()
    {
        using var timer = new GpuPartTimer(_stamps, () => _now);
        Draw(timer, terrain: 2, grass: 1);
        Assert.Null(timer.Latest);
        _now = 0.5;
        Draw(timer, terrain: 4, grass: null);
        Draw(timer, terrain: 100, grass: null);
        _now = 1;
        // Two frames are in flight, so the last one is not known yet.
        Draw(timer, terrain: 8, grass: null);
        Assert.Equal(new GpuTimes(3.5, null, 3, 1, null), timer.Latest);

        // The next second starts from nothing.
        _now = 2;
        Draw(timer, terrain: 1, grass: null);
        Assert.Equal(new GpuTimes(100, null, 100, null, null), timer.Latest);
    }

    [Fact]
    public void MeasuresNothingWhileNobodyLooks()
    {
        using var timer = new GpuPartTimer(_stamps, () => _now);
        Draw(timer, terrain: 2, grass: 1);
        _now = 1;
        timer.BeginFrame(wanted: true);
        Assert.NotNull(timer.Latest);
        timer.BeginFrame(wanted: false);
        Assert.Null(timer.Latest);
        int before = _stamps.Count;
        timer.Start(GpuPart.Terrain);
        timer.Stop(GpuPart.Terrain);
        timer.BeginFrame(wanted: false);
        Assert.Equal(before, _stamps.Count);
    }

    [Fact]
    public void DoesNothingOnACardWithoutAClock()
    {
        _stamps.Supported = false;
        using var timer = new GpuPartTimer(_stamps, () => _now);
        Draw(timer, terrain: 2, grass: 1);
        _now = 1;
        Draw(timer, terrain: 2, grass: 1);
        Assert.Null(timer.Latest);
        Assert.Equal(0, _stamps.Count);
    }

    private void Draw(GpuPartTimer timer, int terrain, int? grass)
    {
        timer.BeginFrame(wanted: true);
        timer.Start(GpuPart.Terrain);
        _stamps.Time += terrain;
        timer.Stop(GpuPart.Terrain);
        if (grass is { } g)
        {
            timer.Start(GpuPart.Grass);
            _stamps.Time += g;
            timer.Stop(GpuPart.Grass);
        }
        timer.Stop(GpuPart.Frame);
    }

    /// <summary>A card whose clock the test moves, in milliseconds. Stamps can be read only once the frame after the next has begun.</summary>
    private sealed class Stamps : ITimeStamps
    {
        private readonly Dictionary<uint, (int Time, int Frame)> _written = [];
        private int _frame;
        public int Time, Count;
        public bool Supported { get; set; } = true;
        public void BeginFrame() => _frame++;
        public void Reset(uint first, uint count)
        {
            for (uint slot = first; slot < first + count; slot++) _written.Remove(slot);
        }
        public void Stamp(uint slot)
        {
            Count++;
            _written.Add(slot, (Time, _frame)); // Throws when the slot was not reset.
        }
        public bool Finished(uint slot) => _written[slot].Frame <= _frame - Gpu.FramesInFlight;
        public ulong Nanoseconds(uint slot)
        {
            Assert.True(Finished(slot) && Finished(slot + 1));
            return (ulong)(_written[slot + 1].Time - _written[slot].Time) * 1_000_000;
        }
        public void Dispose() { }
    }
}
