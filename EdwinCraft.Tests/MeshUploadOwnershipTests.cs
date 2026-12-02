using System.Numerics;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Meshing;

namespace EdwinCraft.Tests;

public class MeshUploadOwnershipTests
{
    private sealed class Handle : IChunkGpuMesh
    {
        public ulong AllocatedBytes => 4096;
        public bool CanReuse => false;
        public int Disposals;
        public void Dispose() => Disposals++;
    }

    private sealed class Factory : IChunkGpuMeshFactory, IDisposable
    {
        public bool Full;
        public Matrix4x4 LastModel;
        public readonly List<Handle> Handles = new();
        public int Disposals;
        public IChunkGpuMesh Create(ReadOnlySpan<uint> faces) => throw new InvalidOperationException("Transform must be provided.");
        public IChunkGpuMesh Create(ReadOnlySpan<uint> faces, Matrix4x4 model)
        {
            if (Full) throw new InvalidOperationException("Capacity exhausted.");
            LastModel = model;
            var handle = new Handle(); Handles.Add(handle); return handle;
        }
        public void Update(IChunkGpuMesh mesh, ReadOnlySpan<uint> faces) => throw new InvalidOperationException("Live allocations must not be overwritten.");
        public void Dispose() => Disposals++;
    }

    private sealed class Mesh(EngineSession session, ChunkData data) : BaseMesher(session.ChunkProvider, session.BlockRegistry)
    {
        public void Build()
        {
            SourceChunkData = data;
            SourceMeshRevision = data.MeshRevision;
            AddFace(0, 0, 0, 0, 0);
            model = Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(32, -64, 96);
        }
    }

    [Fact]
    public void FailedUploadRetainsCpuDataAndOldMeshUntilReplacementIsPublishedAndRetired()
    {
        var factory = new Factory();
        using var session = new EngineSession(new EngineContext(factory));
        var data = new ChunkData(default);
        session.ChunkProvider.Chunkdata[default] = data;
        var old = new Mesh(session, data); old.Build(); old.UploadToGpu();
        Assert.True(session.ChunkProvider.AcceptUpload(old));
        var replacement = new Mesh(session, data); replacement.Build();
        var expected = replacement.CpuFaces.ToArray();
        factory.Full = true;
        Assert.Throws<InvalidOperationException>(replacement.UploadToGpu);
        Assert.False(replacement.IsUploaded);
        Assert.Equal(expected, replacement.CpuFaces.ToArray());
        Assert.Same(old, session.ChunkProvider.LoadedChunks[default]);
        Assert.Equal(0, factory.Handles[0].Disposals);
        factory.Full = false;
        replacement.UploadToGpu();
        Assert.Equal(2, factory.LastModel.M11);
        Assert.Equal(new Vector3(32, -64, 96), factory.LastModel.Translation);
        Assert.True(session.ChunkProvider.AcceptUpload(replacement));
        Assert.Equal(0, factory.Handles[0].Disposals);
        Assert.True(session.ChunkProvider.UnloadQueue.TryDequeue(out var retired));
        retired!.Dispose(); retired.Dispose();
        Assert.Equal(1, factory.Handles[0].Disposals);
        session.Dispose();
        Assert.Equal(1, factory.Handles[1].Disposals);
        Assert.Equal(1, factory.Disposals);
    }
}
