using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Terrain.Chunks;

namespace EdwinCraft.Core.Jobs;

/// <summary>Builds a CPU mesh for one uniquely identified request.</summary>
public class MeshGenerateJob : IJob
{
    private readonly MeshRequest _request;
    private readonly ChunkProvider _provider;
    private Action? _release;
    // Deterministic synchronization point for tests of edits during an in-flight build.
    internal Action<BaseMesher>? BeforePublish { get; init; }

    public MeshGenerateJob(MeshRequest request, ChunkProvider provider, Action? release = null)
    {
        _request = request;
        _provider = provider;
        _release = release;
    }

    public void Execute(JobContext context)
    {
        try
        {
            if (!_provider.QueuedForMeshing.TryGetValue(_request.Coord, out long generation) ||
                generation != _request.Generation || !_provider.Chunkdata.TryGetValue(_request.Coord, out var data)) return;

            BaseMesher mesh = data.IsSmooth ? new SmoothLodMesher(_request.Coord, data, _provider, context.BlockRegistry) : _request.Coord.LodLevel switch
            {
                0 => new Lod0Mesher(_request.Coord, data, _provider, context.BlockRegistry),
                1 => new Lod1Mesher(_request.Coord, data, _provider, context.BlockRegistry),
                2 => new Lod2Mesher(_request.Coord, data, _provider, context.BlockRegistry),
                <= Settings.GameSettings.MaxLodLevels => new CoarseLodMesher(_request.Coord, data, _provider, context.BlockRegistry),
                _ => throw new InvalidOperationException($"Invalid LOD {_request.Coord.LodLevel}")
            };
            mesh.ReturnUnusedBuffer();
            _provider.Metrics.Meshed();
            try
            {
                BeforePublish?.Invoke(mesh);
                // Only the request that still owns the marker can publish its result.
                if (_provider.CompleteMeshRequest(_request))
                    (_request.Urgent ? _provider.UrgentUploadQueue
                        : _request.Coord.LodLevel > 0 ? _provider.FarUploadQueue : _provider.UploadQueue).Enqueue(mesh);
                else mesh.Dispose();
            }
            catch { mesh.Dispose(); throw; }
        }
        finally { Discard(context); }
    }

    public void Discard(JobContext? context)
    {
        _provider.CompleteMeshRequest(_request);
        Interlocked.Exchange(ref _release, null)?.Invoke();
    }
}
