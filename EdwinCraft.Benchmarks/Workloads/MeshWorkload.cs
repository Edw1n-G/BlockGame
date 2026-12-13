using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EdwinCraft.Benchmarks.Workloads;

public sealed record FrozenChunk(int X, int Y, int Z, int[] Runs);
public sealed record FrozenNeighborhood(int Version, int Seed, string NodeTree, string NativeSha256, uint FeatureSet, string[] Names, FrozenChunk[] Chunks);

public sealed class MeshWorkload : IDisposable
{
    public string Scenario { get; }
    public ChunkProvider Provider { get; } = new(NullChunkGpuMeshFactory.Instance, settings: WorkloadCatalog.Settings());
    public ChunkData Data { get; }
    private readonly BlockRegistry _registry;
    public MeshWorkload(string scenario, BlockRegistry registry, byte lod = 0)
    {
        if (!WorkloadCatalog.MeshCases.Contains(scenario)) throw new ArgumentException(scenario);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lod, (byte)2);
        Scenario = scenario;
        _registry = registry;
        ushort stone = registry.GetBlockId("core:stone");
        if (scenario == "frozen-terrain")
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FrozenTerrain.json")
                ?? throw new FileNotFoundException("Frozen terrain fixture missing");
            var frozen = JsonSerializer.Deserialize<FrozenNeighborhood>(stream)!;
            if (frozen.Version != WorkloadCatalog.Version || frozen.Chunks.Length != 27)
                throw new InvalidDataException("Unexpected frozen workload version/neighborhood");
            foreach (var chunk in frozen.Chunks)
            {
                var blocks = new ushort[4096]; int offset = 0;
                for (int i = 0; i < chunk.Runs.Length; i += 2)
                {
                    ushort id = registry.GetBlockId(frozen.Names[chunk.Runs[i]]);
                    int count = chunk.Runs[i + 1];
                    if (count <= 0 || offset + count > blocks.Length) throw new InvalidDataException("Invalid frozen run");
                    Array.Fill(blocks, id, offset, count); offset += count;
                }
                if (offset != blocks.Length) throw new InvalidDataException("Incomplete frozen chunk");
                var coord = new ChunkCoord(chunk.X, chunk.Y, chunk.Z, lod);
                if (!Provider.Chunkdata.TryAdd(coord, new ChunkData(coord, blocks))) throw new InvalidDataException("Duplicate frozen chunk");
            }
        }
        else
        {
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                var coord = new ChunkCoord(dx, dy, dz, lod);
                ushort[]? blocks = null;
                if (scenario == "occluded-solid" || (dx == 0 && dy == 0 && dz == 0 && scenario != "null-air"))
                {
                    blocks = new ushort[4096];
                    for (int x = 0; x < 16; x++)
                    for (int y = 0; y < 16; y++)
                    for (int z = 0; z < 16; z++)
                        if (scenario is "exposed-solid" or "occluded-solid" || scenario == "floor" && y < 8 || scenario == "checkerboard" && (x + y + z) % 2 == 0)
                            blocks[ChunkData.ToIndex(x, y, z)] = stone;
                }
                Provider.Chunkdata[coord] = blocks is null ? new ChunkData(coord) : new ChunkData(coord, blocks);
            }
        }
        Data = Provider.Chunkdata[new ChunkCoord(0, 0, 0, lod)];
    }

    /// <param name="bitmask">LOD0 only: build with the experimental <see cref="BitmaskLod0Mesher"/> instead.</param>
    public BaseMesher Build(bool bitmask = false) => bitmask && Data.Coord.LodLevel == 0
        ? new BitmaskLod0Mesher(Data.Coord, Data, Provider, _registry)
        : Data.Coord.LodLevel switch
    {
        0 => new Lod0Mesher(Data.Coord, Data, Provider, _registry),
        1 => new Lod1Mesher(Data.Coord, Data, Provider, _registry),
        2 => new Lod2Mesher(Data.Coord, Data, Provider, _registry),
        _ => throw new InvalidOperationException("Unsupported mesh LOD")
    };
    public static ReadOnlySpan<byte> Vertices(BaseMesher mesh) => PackedFaceDecoder.Vertices(mesh);
    public static ReadOnlySpan<uint> Indices(BaseMesher mesh) => PackedFaceDecoder.Indices(mesh);
    public static int Summary(BaseMesher mesh) => mesh.CpuFaces.Length / 2 * 70;

    public string Fingerprint()
    {
        using var stream = new MemoryStream();
        foreach (var chunk in Provider.Chunkdata.Values.OrderBy(c => c.Coord.X).ThenBy(c => c.Coord.Y).ThenBy(c => c.Coord.Z))
        {
            stream.WriteByte(chunk.Blocks is null ? (byte)0 : (byte)1);
            if (chunk.Blocks is { } blocks) stream.Write(MemoryMarshal.AsBytes(blocks.AsSpan()));
        }
        return WorkloadEnvironment.Hash(stream.ToArray());
    }

    public void ValidateRetainedState()
    {
        if (Provider.Chunkdata.Count != 27 || Provider.FaceListPool.Count != 1 ||
            !Provider.UploadQueue.IsEmpty || !Provider.UnloadQueue.IsEmpty ||
            Provider.LoadedChunks.Count != 0 || !Provider.PendingMeshRequests.IsEmpty || !Provider.QueuedForMeshing.IsEmpty)
            throw new InvalidOperationException("CPU workload leaked buffers or changed queues/neighborhood");
    }
    public void Dispose() => Provider.Dispose();
}
