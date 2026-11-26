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
public class Renderer
{
    private static GL _gl = null!;

    private static ShaderManager _terrainshader = null!;
    private static TextureArray _terrainTexture = null!;
    private static Camera _camera = null!;
    
    public ChunkProvider ChunkProvider { get; set; }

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

    internal EdwinCraft.Core.Terrain.Selection.ChunkSelectionRegion? CoverageRegion { get; set; }
    public int TargetResident { get; private set; }
    public int TargetDrawn { get; private set; }
    
    /// <summary>Uploads meshes with an approximate 5 ms budget, draws visible chunks, and disposes retired meshes.</summary>
    public unsafe void Render()
    {
        long startTimestamp = Stopwatch.GetTimestamp();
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

        TargetResident = 0; TargetDrawn = 0;
        foreach (var kvp in ChunkProvider.LoadedChunks) 
        {
            BaseMesher chunk = kvp.Value;
            
            bool inTarget = CoverageRegion?.Contains(kvp.Key) == true;
            if (inTarget) TargetResident++;
            if (chunk.IsEmpty) continue;
            if (!frustum.IsInFrustum(chunk.ChunkPosition)) continue;
            if (chunk.GpuMesh is GlChunkMesh mesh)
            {
                mesh.Render(_terrainshader, chunk.Model, chunk.IndexCount);
                if (inTarget) TargetDrawn++;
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
        _terrainshader.Dispose();
        _terrainTexture.Dispose();
        ChunkProvider.Dispose();
        _gl.Dispose();
    }
    
    public void FramebufferResize(Vector2D<int> size)
    {
        _gl.Viewport(size);
        _camera.AspectRatio = (float)size.X / size.Y;
    }
}
