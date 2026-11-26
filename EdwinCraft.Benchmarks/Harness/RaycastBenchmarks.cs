using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using Silk.NET.Maths;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("physics-raycast")]
public class RaycastBenchmarks
{
    [Params("axis-hit", "diagonal-miss")] public string Scenario { get; set; } = null!;
    private ChunkProvider _provider = null!;
    private Physics _physics = null!;
    private Vector3D<float> _direction;
    private static readonly Vector3D<float> Start = new(-8.5f, 3.5f, 4.5f);

    [GlobalSetup]
    public void Setup()
    {
        _provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance, settings: WorkloadCatalog.Settings());
        var coord = new ChunkCoord(1, 0, 0, 0);
        var chunk = new ChunkData(coord);
        chunk.SetBlock(0, 3, 4, 1);
        _provider.Chunkdata[coord] = chunk;
        _physics = new Physics(new Raycaster(_provider));
        _direction = Scenario == "axis-hit" ? new(1, 0, 0) : new(1, 1, 1);
        var result = CastRay();
        if (result.Hit != (Scenario == "axis-hit") || result.Hit &&
            (result.HitPosition != new Vector3D<int>(16, 3, 4) || result.HitNormal != new Vector3D<int>(-1, 0, 0)))
            throw new InvalidOperationException("Incorrect raycast result");
        RunEvidence.Child(GetType(), Scenario, outputFingerprint: EvidenceJson.Fingerprint(new { result.Hit,
            position = new[] { result.HitPosition.X, result.HitPosition.Y, result.HitPosition.Z },
            normal = new[] { result.HitNormal.X, result.HitNormal.Y, result.HitNormal.Z } }));
    }

    [Benchmark] public BlockResult CastRay() => _physics.CastRay(Start, _direction, 48);
    [GlobalCleanup] public void Cleanup() => _provider.Dispose();
}
