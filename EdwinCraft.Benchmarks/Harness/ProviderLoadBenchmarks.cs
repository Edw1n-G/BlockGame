using BenchmarkDotNet.Attributes;
using EdwinCraft.Benchmarks.Comparison;
using EdwinCraft.Benchmarks.Workloads;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Benchmarks.Harness;

[ScenarioFamily("provider-load")]
public class ProviderLoadBenchmarks
{
    [Params("three-readers-one-writer")] public string Scenario { get; set; } = null!;
    public const int OperationsPerLane = 2048;
    private ChunkProvider _provider = null!;

    [GlobalSetup]
    public void Setup()
    {
        _provider = new ChunkProvider(NullChunkGpuMeshFactory.Instance, settings: WorkloadCatalog.Settings());
        for (int i = 0; i < 8; i++)
        {
            var coord = new ChunkCoord(i, 0, 0, 0);
            var data = new ChunkData(coord);
            data.SetBlock(1, 1, 1, (ushort)(i + 1));
            _provider.Chunkdata[coord] = data;
        }
        var sum = ReadAndModify();
        if (sum != 3 * (OperationsPerLane / 8) * 36 + OperationsPerLane)
            throw new InvalidOperationException("Incorrect concurrent block access result");
        for (int i = 0; i < 8; i++)
            if (_provider.GetBlockAt(i * 16 + 1, 2, 1) != 2) throw new InvalidOperationException("Missing final write");
        RunEvidence.Child(GetType(), Scenario, outputFingerprint: EvidenceJson.Fingerprint(sum));
    }

    [Benchmark]
    public int ReadAndModify()
    {
        using var start = new Barrier(4);
        var readers = new Task<int>[3];
        for (int reader = 0; reader < readers.Length; reader++)
            readers[reader] = Task.Run(() =>
            {
                Rendezvous();
                int sum = 0;
                for (int i = 0; i < OperationsPerLane; i++)
                    sum += _provider.GetBlockAt((i % 8) * 16 + 1, 1, 1);
                return sum;
            });

        int writes = 0;
        try
        {
            Rendezvous();
            for (int i = 0; i < OperationsPerLane; i++)
                if (_provider.ModifyBlock((i % 8) * 16 + 1, 2, 1, (ushort)(1 + (i / 8) % 2))) writes++;
        }
        finally { Task.WaitAll(readers); }
        return writes + readers.Sum(reader => reader.Result);

        void Rendezvous()
        {
            if (!start.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Provider lanes did not start");
        }
    }

    [GlobalCleanup] public void Cleanup() => _provider.Dispose();
}
