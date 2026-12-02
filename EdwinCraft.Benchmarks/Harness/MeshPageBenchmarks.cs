using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("mesh-pages")]
public class MeshPageBenchmarks
{
    [Params("churn-128", "churn-256", "churn-512", "churn-1024", "churn-2048")]
    public string Scenario { get; set; } = "churn-512";
    private MeshPageAllocator _allocator = null!;
    private readonly MeshPageAllocator.Allocation?[] _live = new MeshPageAllocator.Allocation?[256];
    public static int PageSize(string scenario) => int.Parse(scenario.Split('-')[1], System.Globalization.CultureInfo.InvariantCulture);

    [GlobalSetup]
    public void Setup()
    {
        _allocator = new(64 * 1024 * 1024, PageSize(Scenario), 8);
        long faces = Churn();
        if (faces != 1019136 || _allocator.UsedPages != 0 || _allocator.UsedFaces != 0)
            throw new InvalidOperationException("Allocator workload leaked pages or lost faces.");
        RunEvidence.Child(GetType(), Scenario, input: new { pages = PageSize(Scenario), chunks = 256 }, outputFingerprint: faces.ToString());
    }

    [Benchmark]
    public long Churn()
    {
        long faces = 0;
        for (int i = 0; i < _live.Length; i++)
        {
            int count = 1 + (i * 73 % 4096);
            if (!_allocator.TryAllocate(count, out _live[i])) throw new InvalidOperationException("Unexpected capacity limit.");
            faces += count;
        }
        // Allocate replacement first, then free old pages; alternate slots to leave holes.
        for (int parity = 0; parity < 2; parity++)
        for (int i = parity; i < _live.Length; i += 2)
        {
            int count = 1 + (i * 97 % 4096);
            if (!_allocator.TryAllocate(count, out var replacement)) throw new InvalidOperationException("Unexpected capacity limit.");
            _allocator.Free(_live[i]!, 0);
            _live[i] = replacement;
            faces += count;
        }
        foreach (var mesh in _live) _allocator.Free(mesh!, 0);
        return faces;
    }
}

