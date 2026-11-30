using EdwinCraft.Core.Engine;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Textures;
using System.Diagnostics;
using Silk.NET.Maths;
using Silk.NET.OpenGL;

namespace EdwinCraft.Graphics;

/// <summary>Uploads and draws chunk meshes. All GPU operations must run on the main thread.</summary>
public class Renderer : IDisposable
{
    private GL _gl = null!;

    private ShaderManager _terrainshader = null!;
    private TextureArray _terrainTexture = null!;
    private Camera _camera = null!;
    private bool _disposed;
    
    public ChunkProvider ChunkProvider { get; set; }
    private GlGpuMemory? _gpuMemory;
    private long _nextMemoryQuery;

    public Renderer(ChunkProvider? chunkProvider = null)
    {
        ChunkProvider = chunkProvider ?? EngineContext.Current?.ChunkProvider ?? ChunkProvider.Current;
    }
    
    public unsafe void Setup(Camera camera, GL gl, TextureArray terrainTexture, ChunkProvider? chunkProvider = null)
    {
        if (chunkProvider != null)
        {
            ChunkProvider = chunkProvider;
        }

        _gl = gl;
        _gpuMemory = new GlGpuMemory(gl);
        var available = _gpuMemory.AvailableBytes();
        ChunkProvider.VramPool.UpdateAvailableMemory(available);
        Console.WriteLine(available.HasValue
            ? $"[GPU memory] Free: {available.Value / (1024 * 1024)} MiB; initial idle buffer budget: {ChunkProvider.VramPool.BudgetBytes / (1024 * 1024)} MiB (adaptive)."
            : "[GPU memory] Free GPU memory unavailable; idle buffer retention disabled.");
        _nextMemoryQuery = 0;
        _gl.ClearColor(100f / 255f, 149f / 255f, 237f / 255f, 1f); // CornflowerBlue
        
        _camera = camera;
        _terrainshader = new ShaderManager(_gl, "shader.vert", "shader.frag");
        _terrainTexture = terrainTexture;
        
        _gl.Enable(EnableCap.Multisample);
    }

    public void SetCamera(Camera camera)
    {
        _camera = camera;
    }

    internal EdwinCraft.Diagnostics.FrameCoverage? Coverage { get; set; }
    
    /// <summary>Uploads meshes with an approximate 5 ms budget, draws visible chunks, and disposes retired meshes.</summary>
    public unsafe void Render()
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        if (startTimestamp >= _nextMemoryQuery)
        {
            ChunkProvider.VramPool.UpdateAvailableMemory(_gpuMemory?.AvailableBytes());
            _nextMemoryQuery = startTimestamp + Stopwatch.Frequency;
        }
        long maxTicks = (long)(5.0 / 1000.0 * Stopwatch.Frequency);
        
        Frustum frustum = _terrainshader.Use(_gl, _camera);
        _terrainshader.BindTexture(_terrainTexture);

        while (ChunkProvider.UploadQueue.TryDequeue(out BaseMesher? chunk))
        {
            if (!ChunkProvider.IsUploadCurrent(chunk))
            {
                chunk.Dispose();
                continue;
            }
            
            chunk.UploadToGpu();
            ChunkProvider.Metrics.Uploaded();

            ChunkProvider.AcceptUpload(chunk);
            
            if (Stopwatch.GetTimestamp() - startTimestamp >= maxTicks)
            {
                break;
            }
        }

        Coverage?.Reset();
        foreach (var kvp in ChunkProvider.LoadedChunks) 
        {
            BaseMesher chunk = kvp.Value;
            
            bool inTarget = Coverage?.Visit(kvp.Key) == true;
            if (chunk.IsEmpty) continue;
            if (!frustum.IsInFrustum(chunk.ChunkPosition)) continue;
            if (chunk.GpuMesh is GlChunkMesh mesh)
            {
                mesh.Render(_terrainshader, chunk.Model, chunk.IndexCount);
                Coverage?.Submit(inTarget);
            }
        }
        
        while (ChunkProvider.UnloadQueue.TryDequeue(out BaseMesher? chunk))
        {
            chunk.Dispose();
        }
    }
    
    public void Clear()
    {
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
    }
    
    public void Dispose()
    {
        if (_disposed) return;
        // Game owns the texture, EngineContext owns chunks, and StateManager owns GL.
        _terrainshader.Dispose();
        _disposed = true;
    }
    
    public void FramebufferResize(Vector2D<int> size)
    {
        _gl.Viewport(size);
        _camera.AspectRatio = (float)size.X / size.Y;
    }
}
