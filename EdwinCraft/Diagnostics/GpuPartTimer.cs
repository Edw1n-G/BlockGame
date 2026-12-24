using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Diagnostics;

/// <summary>What <see cref="GpuPartTimer"/> measures. Parts other than <see cref="Frame"/> follow each other.</summary>
public enum GpuPart
{
    /// <summary>Everything up to the finished picture with its UI.</summary>
    Frame,
    /// <summary>Building what the shadow rays can meet. The rays themselves belong to what they shade, mostly the terrain.</summary>
    Shadows,
    /// <summary>Choosing, culling and drawing the terrain.</summary>
    Terrain,
    Grass,
    /// <summary>Everything that stands or moves in the world: trees, far plants, characters, doors, particles, rain.</summary>
    Objects
}

/// <summary>Average milliseconds of the graphics card per frame; null for a part that was not drawn.</summary>
public readonly record struct GpuTimes(double? Frame, double? Shadows, double? Terrain, double? Grass, double? Objects);

/// <summary>
/// Measures how long the graphics card takes for the parts of a frame, for the debug overlay. The times of a frame are
/// read when its stamps are used again, which waits for the card anyway. Main thread only.
/// </summary>
/// <param name="now">Clock in seconds.</param>
internal sealed class GpuPartTimer(ITimeStamps stamps, Func<double> now) : IDisposable
{
    private const int Parts = (int)GpuPart.Objects + 1;
    /// <summary>Stamps it needs: before and after each part, for every frame in flight.</summary>
    public const uint Slots = SlotsPerFrame * Gpu.FramesInFlight;
    private const uint SlotsPerFrame = Parts * 2;
    private readonly double[] _sums = new double[Parts];
    private readonly int[] _counts = new int[Parts];
    // The parts each frame in flight has stamps of.
    private readonly bool[,] _stopped = new bool[Gpu.FramesInFlight, Parts];
    private uint _frame;
    private double _since = now();
    private bool _measuring;

    /// <summary>Averages over the last full second; null until the first has passed or without a clock on the card.</summary>
    public GpuTimes? Latest { get; private set; }

    /// <summary>Starts a frame, before anything is drawn. Nothing is measured until the next call when not <paramref name="wanted"/>.</summary>
    public void BeginFrame(bool wanted)
    {
        if (!stamps.Supported) return;
        _frame = (_frame + 1) % Gpu.FramesInFlight;
        ReadFrame();
        _measuring = wanted;
        if (!wanted)
        {
            Clear();
            Latest = null;
            return;
        }
        if (now() - _since >= 1)
        {
            Latest = new(Average(GpuPart.Frame), Average(GpuPart.Shadows), Average(GpuPart.Terrain), Average(GpuPart.Grass), Average(GpuPart.Objects));
            Clear();
        }
        stamps.Reset(_frame * SlotsPerFrame, SlotsPerFrame);
        Start(GpuPart.Frame);
    }

    public void Start(GpuPart part)
    {
        if (_measuring) stamps.Stamp(SlotOf((int)part));
    }

    public void Stop(GpuPart part)
    {
        if (!_measuring) return;
        stamps.Stamp(SlotOf((int)part) + 1);
        _stopped[_frame, (int)part] = true;
    }

    private uint SlotOf(int part) => _frame * SlotsPerFrame + (uint)part * 2;

    private void ReadFrame()
    {
        stamps.BeginFrame();
        for (int part = 0; part < Parts; part++)
        {
            if (!_stopped[_frame, part]) continue;
            _stopped[_frame, part] = false;
            _sums[part] += stamps.Nanoseconds(SlotOf(part)) / 1_000_000d;
            _counts[part]++;
        }
    }

    private double? Average(GpuPart part) => _counts[(int)part] > 0 ? _sums[(int)part] / _counts[(int)part] : null;

    private void Clear()
    {
        Array.Clear(_sums);
        Array.Clear(_counts);
        _since = now();
    }

    public void Dispose() => stamps.Dispose();
}
