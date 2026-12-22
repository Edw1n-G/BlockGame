using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Engine;
using EdwinCraft.Graphics.Chunks;
using EdwinCraft.Core.Terrain.Meshing;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Chunks;
using EdwinCraft.Core.Terrain.Lod;
using EdwinCraft.Core.Terrain;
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
    // Same shaders built with FLUID_DITHER: water drawn see-through. Null when there is no fluid block.
    private ShaderManager? _fluidShader;
    private ShaderManager _activeShader = null!;
    private Sky? _sky;
    private readonly System.Diagnostics.Stopwatch _cloudClock = System.Diagnostics.Stopwatch.StartNew();
    private TextureArray _terrainTexture = null!;
    private Camera _camera = null!;
    private readonly ChunkDrawList _drawList = new();
    private bool _disposed;
    
    public ChunkProvider ChunkProvider { get; set; }
    private GlGpuMemory? _gpuMemory;
    private GlChunkMeshFactory? _pagedMeshes;
    private long _nextMemoryQuery;
    private BlockHighlight? _highlight;
    private GrassRenderer? _grass;
    /// <summary>Debug view (F9): terrain is drawn as triangle edges, so face and chunk structure show.</summary>
    public bool Wireframe { get; set; }
    /// <summary>Debug view: outlines the chunk the camera is in.</summary>
    public bool ChunkBorders { get; set; }
    /// <summary>Debug view (F4): terrain tinted by LOD level, smooth-terrain skirts in magenta.</summary>
    public bool LodColors { get; set; }
    /// <summary>Low-poly characters (player figure, NPCs) to draw after the terrain.</summary>

    /// <summary>Rain strength in [0, 1]; darkens the sky and the terrain light.</summary>
    public float RainIntensity { get; set; }
    /// <summary>How much full rain darkens sky and light.</summary>
    public const float RainDarkening = 0.35f;
    /// <summary>Light of a lightning flash in [0, 1]; brightens the sky and the terrain light.</summary>
    public float Lightning { get; set; }
    private static readonly System.Numerics.Vector3 LightningSky = new(0.72f, 0.77f, 0.95f);
    /// <summary>Block-break debris to draw after the terrain; null draws none.</summary>
    private readonly List<EdwinCraft.Graphics.Passes.IRenderPass> _passes = [];

    /// <summary>The GL context, for features that create their own render passes.</summary>
    public GL Gl => _gl;

    /// <summary>
    /// Adds an effect drawn after the terrain every frame, in <see cref="EdwinCraft.Graphics.Passes.IRenderPass.Order"/>;
    /// the renderer disposes it. Call after <see cref="Setup"/>.
    /// </summary>
    public void AddPass(EdwinCraft.Graphics.Passes.IRenderPass pass)
    {
        _passes.Add(pass);
        _passes.Sort((a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>World position of the block to outline this frame, or null for none.</summary>
    public System.Numerics.Vector3? HighlightedBlock { get; set; }
    /// <summary>What part of its cell <see cref="HighlightedBlock"/> fills.</summary>
    public EdwinCraft.Core.Blocks.BlockShape HighlightedShape { get; set; }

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
        _pagedMeshes = ChunkProvider.GpuMeshFactory as GlChunkMeshFactory;
        _pagedMeshes?.UpdateBudget(available);
        _nextMemoryQuery = 0;
        _gl.ClearColor(100f / 255f, 149f / 255f, 237f / 255f, 1f); // CornflowerBlue
        
        _camera = camera;
        // GPU culling reads chunk origins from the node array instead of the transform buffer.
        string[] source = _pagedMeshes?.Culler != null ? ["NODE_TABLE"] : [];
        _lightWays = new LightWaysTexture(_gl);
        _terrainshader = new ShaderManager(_gl, "shader.vert", "shader.frag", source);
        _activeShader = _terrainshader;
        var registry = EngineContext.Current?.BlockRegistry ?? BlockDefinitionLoader.Current;
        if (registry.FluidId != 0)
            _fluidShader = new ShaderManager(_gl, "shader.vert", "shader.frag", [.. source, "FLUID_DITHER"])
            {
                FluidLayer = registry.Get(registry.FluidId, BlockDefinitionLoader.Top)
            };
        // Tinted top textures come from the block files ("tint": "grass" / "leaves"); -1 leaves the shader's tint off.
        ushort grassId = registry.FirstWithTint("grass"), leavesId = registry.FirstWithTint("leaves");
        float grass = grassId != 0 ? registry.Get(grassId, BlockDefinitionLoader.Top) : -1;
        float leaves = leavesId != 0 ? registry.Get(leavesId, BlockDefinitionLoader.Top) : -1;
        // Moving textures ("scroll" / "wobble" in block files: water, lava).
        var animations = registry.TextureAnimations().Take(ShaderManager.MaxTextureAnimations)
            .Select(a => new System.Numerics.Vector4(a.Layer, a.Scroll.X, a.Scroll.Y, a.Wobble)).ToArray();
        foreach (var shader in new[] { _terrainshader, _fluidShader })
            if (shader != null) { shader.GrassLayer = grass; shader.LeavesLayer = leaves; shader.TextureAnimations = animations; }
        _highlight = new BlockHighlight(_gl);
        if (_pagedMeshes != null && grassId != 0) _grass = new GrassRenderer(_gl, _pagedMeshes, (int)grass);
        _sky = new Sky(_gl);
        _terrainTexture = terrainTexture;
        
        _gl.Enable(EnableCap.Multisample);
    }

    /// <summary>Smallest far plane; the far terrain levels push it out to their fog end.</summary>
    public const float MinFarPlane = 1500f;

    /// <summary>Far plane for a fog end: the fogged-out terrain behind it never needs depth.</summary>
    internal static float FarPlaneFor(float fogEnd) => Math.Max(MinFarPlane, fogEnd + 256f);

    // Far chunks give way octant by octant: each child one level down with a published mesh (empty meshes count)
    // hides its octant.
    private byte ResidentChildren(ChunkCoord parent) => LodTree.ResidentChildMask(parent, ChunkProvider.LoadedChunks);
    /// <summary>Uploads every queued mesh without a time budget; false when the GPU page budget is full.</summary>
    private bool UploadAll(System.Collections.Concurrent.ConcurrentQueue<BaseMesher> queue)
    {
        int count = queue.Count;
        for (int i = 0; i < count && queue.TryDequeue(out BaseMesher? chunk); i++)
        {
            if (!ChunkProvider.IsUploadCurrent(chunk))
            {
                chunk.Dispose();
                continue;
            }
            if (_pagedMeshes != null && !_pagedMeshes.CanUpload(checked((int)chunk.FaceCount), MeshUse.Edit))
            {
                queue.Enqueue(chunk);
                return false;
            }
            long uploadStart = Stopwatch.GetTimestamp();
            chunk.UploadToGpu();
            ChunkProvider.Metrics.Uploaded(Stopwatch.GetTimestamp() - uploadStart);
            ChunkProvider.AcceptUpload(chunk);
        }
        return true;
    }


    /// <summary>
    /// Uploads queued meshes until the queue is empty (true) or the deadline passes or the GPU budget is full (false).
    /// </summary>
    private bool UploadWithin(System.Collections.Concurrent.ConcurrentQueue<BaseMesher> queue, long deadline, MeshUse use)
    {
        while (queue.TryDequeue(out BaseMesher? chunk))
        {
            if (!ChunkProvider.IsUploadCurrent(chunk))
            {
                chunk.Dispose();
                continue;
            }
            if (_pagedMeshes != null && !_pagedMeshes.CanUpload(checked((int)chunk.FaceCount), use))
            {
                // Keep CPU ownership and the previous resident mesh; retry after retirement, budget recovery
                // or once the GPU has consumed earlier staged copies.
                queue.Enqueue(chunk);
                return false;
            }
            long uploadStart = Stopwatch.GetTimestamp();
            chunk.UploadToGpu();
            ChunkProvider.Metrics.Uploaded(Stopwatch.GetTimestamp() - uploadStart);
            ChunkProvider.AcceptUpload(chunk);
            if (Stopwatch.GetTimestamp() >= deadline) return false;
        }
        return true;
    }

    /// <summary>Grass ends inside the meshed LOD0 chunks (the outer two may still wait for neighbors), so it thins out instead of stopping at a chunk border.</summary>
    internal static float GrassRadius(int grassDistance, int renderDistanceChunks) => Math.Min(grassDistance, Math.Max(1, renderDistanceChunks - 2) * 16);

    /// <summary>Opaque-fog distance in blocks for a horizontal render distance in chunks.</summary>
    internal static float FogEndFor(int renderDistanceChunks) => Math.Max(1, renderDistanceChunks - 0.5f) * 16;

    /// <summary>
    /// Camera that only changes the view (the F1 debug camera): culling, LOD choice and streaming stay on the camera
    /// from <see cref="SetCamera"/>, and that camera's frustum is outlined. Null shows the main camera's view.
    /// </summary>
    public Camera? ViewCamera { get; set; }

    public void SetCamera(Camera camera)
    {
        _camera = camera;
    }

    internal EdwinCraft.Diagnostics.FrameCoverage? Coverage { get; set; }

    /// <summary>Loads the far terrain this renderer asks for; <see cref="UpdateFarTerrain"/> hands it the requests.</summary>
    internal LodStreamer? FarTerrain { get; set; }
    /// <summary>Whether the latest known frame had all its far terrain.</summary>
    internal bool FarTerrainSettled => FarTerrain is not { } streamer || streamer.Settled && (_pagedMeshes?.Culler is not { } culler || culler.ResultFrames > 0);
    private LodTree? _nearTree;
    private readonly List<LodRequest> _cpuRequests = new();
    private long _nextCpuWalk;

    /// <summary>
    /// Loads and unloads far terrain by what the last drawn frames were missing. The GPU reports it; with GPU culling
    /// off the tree's CPU twin walks it ten times per second.
    /// </summary>
    internal void UpdateFarTerrain()
    {
        if (FarTerrain is not { } streamer) return;
        if (_pagedMeshes?.Culler is { } culler)
        {
            streamer.Update(_camera.Position, culler.Requests);
            return;
        }
        if (Environment.TickCount64 >= _nextCpuWalk)
        {
            _nextCpuWalk = Environment.TickCount64 + 100;
            var loaded = ChunkProvider.LoadedChunks;
            _cpuRequests.Clear();
            streamer.RefreshTree();
            streamer.Tree.CollectRequests(_camera.Position,
                coord => loaded.TryGetValue(coord, out var mesh) ? mesh.SourceChunkData?.IsUniform != true : null, _cpuRequests);
        }
        streamer.Update(_camera.Position, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_cpuRequests));
    }
    
    /// <summary>
    /// Main-thread time per frame for mesh uploads. Small enough that a burst of new chunks (crossing a
    /// chunk border, fast flight) cannot push a 144 Hz frame (6.9 ms) past its swap; the queue drains
    /// over the next frames instead. It was 5 ms, counted from the start of the frame.
    /// </summary>
    public const double UploadBudgetMilliseconds = 2.0;

    /// <summary>Uploads meshes within <see cref="UploadBudgetMilliseconds"/>, draws visible chunks, and disposes retired meshes.</summary>
    public unsafe void Render()
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        if (startTimestamp >= _nextMemoryQuery)
        {
            _pagedMeshes?.UpdateBudget(_gpuMemory?.AvailableBytes());
            _nextMemoryQuery = startTimestamp + Stopwatch.Frequency;
        }
        
        var settings = ChunkProvider.Settings;
        // End fog half a chunk inside the selection so the outermost ring never pops in visibly.
        _activeShader = settings.SeeThroughWater && _fluidShader != null ? _fluidShader : _terrainshader;
        FarTerrain?.RefreshTree();
        // The LOD tree loads terrain up to its view distance.
        float terrainEnd = Math.Max(FarTerrain?.Tree.ViewDistance ?? 0, FogEndFor(settings.RenderDistance));
        _activeShader.FogEnd = CameraInLava ? InLavaFogEnd : CameraInWater ? UnderwaterFogEnd : !settings.Fog ? 0 : terrainEnd;
        // Depth must reach the whole loaded terrain (far LOD levels reach thousands of blocks).
        float far = FarPlaneFor(terrainEnd);
        _camera.farPlane = far;
        if (ViewCamera is { } view) view.farPlane = far;
        _activeShader.SnapGrid = VertexSnapGrid;
        _activeShader.LodColors = LodColors;
        // Wrapped hourly so the float keeps its precision in long sessions (moving textures jump once an hour).
        _activeShader.AnimationTime = (float)(_cloudClock.Elapsed.TotalSeconds % 3600);
        _activeShader.FieldOfView = settings.FieldOfView * (Zoomed ? ZoomFactor : 1 + SprintFovBoost * SprintFovBlend);
        _activeShader.CarriedLights = CarriedLights;
        _lightWays.Bind();
        Frustum frustum = _activeShader.Use(_gl, _camera, ViewCamera);
        if (settings.SkyGradient && _sky != null && !CameraInWater && !CameraInLava)
        {
            float time = TimeOfDay ?? 0.5f;
            float cover = settings.Clouds ? Clouds.Cover(RainIntensity) : 0;
            var cloudColor = System.Numerics.Vector3.Lerp(_activeShader.FogColor, System.Numerics.Vector3.One * _activeShader.Daylight, 0.7f);
            _sky.Angle = DayCycle.SkyAngle(time);
            _sky.MoonPhase = MoonPhase;
            _sky.Draw(_activeShader.View, _activeShader.Projection, _activeShader.FogColor,
                System.Numerics.Vector3.Lerp(DayCycle.ZenithColor(time) * (1 - RainDarkening * Math.Clamp(RainIntensity, 0, 1)), LightningSky, 0.5f * Lightning), DayCycle.SunDirection(time), DayCycle.Night(time),
                cover, Clouds.Offset(_cloudClock.Elapsed.TotalSeconds), cloudColor);
            _activeShader.Use(_gl, _camera, ViewCamera);
        }
        _activeShader.BindTexture(_terrainTexture);

        _pagedMeshes?.BeginUploads();
        // Edited chunks first and all of them, so a broken or placed block shows the frame its mesh is ready
        // and an edit on a chunk border updates both chunks together. The streaming budget starts after them.
        bool uploadsBlocked = !UploadAll(ChunkProvider.UrgentUploadQueue);
        long uploadsStart = Stopwatch.GetTimestamp();
        long deadline = uploadsStart + (long)(UploadBudgetMilliseconds / 1000.0 * Stopwatch.Frequency);
        // Nearby terrain first; far terrain gets what is left of the budget.
        if (!uploadsBlocked && UploadWithin(ChunkProvider.UploadQueue, deadline, MeshUse.Near))
            UploadWithin(ChunkProvider.FarUploadQueue, deadline, MeshUse.Far);

        var coverage = Coverage;
        if (_pagedMeshes?.Culler is { } culler)
        {
            culler.Sync(ChunkProvider, FarTerrain?.Tree ?? (_nearTree ??= new LodTree(settings)), _camera.GetChunkCoord(_camera.Position));
            _pagedMeshes.EndUploads();
            GlLodCuller.Target? target = ViewCamera != null || Wireframe ? null
                : new(_activeShader.View * _activeShader.Projection, Framebuffer, ViewportWidth, ViewportHeight, VertexSnapGrid);
            SetWireframe(Wireframe);
            _pagedMeshes.RenderCulled(frustum, _camera.Position, target, _activeShader.Bind);
            SetWireframe(false);
            if (coverage?.Due() == true) CountCoverage(coverage, frustum);
        }
        else
        {
            _pagedMeshes?.EndUploads();
            BuildDrawList(frustum, coverage);
            SetWireframe(Wireframe);
            _pagedMeshes?.Draw();
            SetWireframe(false);
        }
        if (_pagedMeshes != null) coverage?.Work(_pagedMeshes.FrameCommands, _pagedMeshes.FrameFaces);

        if (settings.GrassDistance > 0 && !CameraInLava)
            _grass?.Draw(ChunkProvider, frustum, _camera.Position, _activeShader, _terrainTexture,
                GrassRadius(settings.GrassDistance, settings.RenderDistance), ViewportHeight, RainIntensity, _pagedMeshes?.Culler?.Objects);

        var origin = _activeShader.Origin;
        if (_passes.Count > 0)
        {
            var frame = new EdwinCraft.Graphics.Passes.FrameContext(_activeShader.View, _activeShader.Projection, origin,
                (ViewCamera ?? _camera).Position, _activeShader.Daylight, _activeShader.FogColor,
                _activeShader.FogEnd * ShaderManager.FogStartFraction, _activeShader.FogEnd, ViewportHeight,
                EdwinCraft.Window.WindowSetup.Window.FramebufferSize.Y, CameraInWater, _terrainTexture, frustum, _camera.Position,
                _pagedMeshes?.Culler?.Objects, _activeShader.RelativeCarriedLights);
            foreach (var pass in _passes) pass.Draw(frame);
        }

        if (ViewCamera is { } debugCamera)
            DrawPlayerFrustum(debugCamera);

        if (ChunkBorders)
            _highlight?.Draw(_activeShader.View, _activeShader.Projection, origin.Relative(ChunkCorner(_camera.Position)),
                new System.Numerics.Vector3(ChunkData.ChunkSize), new System.Numerics.Vector3(1f, 0.85f, 0.1f));

        if (HighlightedBlock is { } block)
        {
            if (MiningProgress > 0) _highlight?.DrawCracks(_activeShader.View, _activeShader.Projection, origin.Relative(block), MiningProgress, HighlightedShape);
            _highlight?.Draw(_activeShader.View, _activeShader.Projection, origin.Relative(block), HighlightedShape);
        }

        while (ChunkProvider.UnloadQueue.TryDequeue(out BaseMesher? chunk))
        {
            chunk.Dispose();
        }
        DepthConvention.EndWorld(_gl);
    }
    
    private bool _wireframeSet;
    private void SetWireframe(bool on)
    {
        if (on == _wireframeSet) return;
        _wireframeSet = on;
        _gl.PolygonMode(TriangleFace.FrontAndBack, on ? PolygonMode.Line : PolygonMode.Fill);
    }

    /// <summary>Counts resident and visible chunks of the benchmark's target region, the job of the CPU path's loop.</summary>
    private void CountCoverage(EdwinCraft.Diagnostics.FrameCoverage coverage, in Frustum frustum)
    {
        coverage.Reset();
        System.Numerics.Vector3? wrapReference = WorldWrap.Enabled ? _camera.Position : null;
        foreach (var chunk in ChunkProvider.GetRenderSnapshot())
            if (coverage.Visit(chunk.ChunkPosition) && !chunk.IsEmpty && frustum.IsInFrustum(chunk.ChunkPosition, wrapReference))
                coverage.Submit(true);
    }

    /// <summary>CPU culling: collects, sorts front to back and turns the visible chunks into draw commands.</summary>
    private void BuildDrawList(Frustum frustum, EdwinCraft.Diagnostics.FrameCoverage? coverage)
    {
        coverage?.Reset();
        _drawList.Begin(_camera.Front);
        // Wrap-around world: each chunk is culled, sorted and drawn at its copy nearest the player.
        System.Numerics.Vector3? wrapReference = WorldWrap.Enabled ? _camera.Position : null;
        foreach (var chunk in ChunkProvider.GetRenderSnapshot())
        {
            bool inTarget = coverage?.Visit(chunk.ChunkPosition) == true;
            if (chunk.IsEmpty) continue;
            if (!frustum.IsInFrustum(chunk.ChunkPosition, wrapReference)) continue;
            if (chunk.ChunkPosition.LodLevel >= 1)
            {
                byte hidden = ResidentChildren(chunk.ChunkPosition);
                if (hidden == 0xFF) continue;
                if (chunk.GpuMesh is GlChunkMesh farMesh) _pagedMeshes?.SetHiddenOctants(farMesh, hidden);
            }
            _drawList.Add(chunk, inTarget, wrapReference);
        }

        _pagedMeshes?.BeginDraw(_camera.Position);
        foreach (var entry in _drawList.Sort())
        {
            var chunk = entry.Chunk;
            if (chunk.GpuMesh is GlChunkMesh mesh)
            {
                _pagedMeshes!.AddDraw(mesh);
                coverage?.Submit(entry.InTarget);
            }
        }
    }

    /// <summary>Color of the player's view frustum seen from the debug camera.</summary>
    private static readonly System.Numerics.Vector3 FrustumColor = new(1f, 0.25f, 0.9f);

    /// <summary>
    /// Outlines the culling frustum of <see cref="_camera"/> (the player's view) as seen from the debug camera. The
    /// far plane is drawn where the terrain ends (the fog distance), since nothing is loaded beyond it.
    /// </summary>
    private void DrawPlayerFrustum(Camera viewer)
    {
        float far = _activeShader.FogEnd > 0 ? Math.Min(_activeShader.FogEnd, _camera.farPlane) : _camera.farPlane;
        var corners = FrustumOutline.Corners(_camera.Front, _camera.Up, _camera.Right, _activeShader.FieldOfView,
            _camera.AspectRatio, _camera.nearPlane, far);
        // Relative to the viewing camera: both positions are nearby, so the difference keeps float precision.
        var eye = _camera.Position - viewer.Position;
        for (int i = 0; i < corners.Length; i++) corners[i] += eye;
        _highlight?.DrawFrustum(_activeShader.View, _activeShader.Projection, corners, FrustumColor);
    }

    /// <summary>World position of the lowest corner of the chunk that holds <paramref name="position"/>.</summary>
    internal static System.Numerics.Vector3 ChunkCorner(System.Numerics.Vector3 position) =>
        new System.Numerics.Vector3(
            MathF.Floor(position.X / ChunkData.ChunkSize),
            MathF.Floor(position.Y / ChunkData.ChunkSize),
            MathF.Floor(position.Z / ChunkData.ChunkSize)) * ChunkData.ChunkSize;

    /// <summary>Terrain vertex snapping grid for the PS1 look (cells per half screen); zero is off.</summary>
    public System.Numerics.Vector2 VertexSnapGrid { get; set; }

    /// <summary>Height in pixels of the target being drawn (the window, or the PS1-look scene); sizes particles.</summary>
    public int ViewportHeight { get; set; } = 720;
    /// <summary>Width in pixels of the target being drawn.</summary>
    public int ViewportWidth { get; set; } = 1280;
    /// <summary>The framebuffer being drawn into: 0 for the window, or the PS1-look scene.</summary>
    public uint Framebuffer { get; set; }
    /// <summary>How far the highlighted block has been mined (0..1); cracks are drawn on it while above 0.</summary>
    public float MiningProgress { get; set; }

    /// <summary>Time of day (see <see cref="DayCycle"/>); null keeps full daylight and the original sky.</summary>
    public float? TimeOfDay { get; set; }
    /// <summary>See <see cref="DayCycle.MoonPhase"/>.</summary>
    public float MoonPhase { get; set; } = 0.5f;

    /// <summary>Whether the viewing camera is inside water: short blue fog, no sky.</summary>
    public bool CameraInWater { get; set; }
    /// <summary>Whether the viewing camera is inside lava: glowing orange fog a few blocks deep, no sky. Wins over water.</summary>
    public bool CameraInLava { get; set; }
    /// <summary>While true (zoom key held) the field of view shrinks by <see cref="ZoomFactor"/>.</summary>
    public bool Zoomed { get; set; }
    /// <summary>0 = normal field of view, 1 = fully widened for sprinting; eased by <see cref="EaseSprintFov"/>.</summary>
    public float SprintFovBlend { get; set; }
    /// <summary>Lights in players' hands in world positions; see <see cref="Graphics.CarriedLights"/>.</summary>
    public System.Numerics.Vector4[] CarriedLights { get; } = Graphics.CarriedLights.Create();
    /// <summary>Brightness of the strongest of them at the player's eyes, for the hand.</summary>
    public float CarriedLightAtEyes { get; set; }
    /// <summary>Where the light of other players' lanterns gets to.</summary>
    public LightWaysTexture LightWays => _lightWays;
    private LightWaysTexture _lightWays = null!; // Set in Setup.
    /// <summary>Extra field of view at full sprint (0.12 = 12 % wider).</summary>
    public const float SprintFovBoost = 0.12f;
    /// <summary>How fast the sprint field of view follows the sprint key, per second.</summary>
    public const float SprintFovRate = 8f;

    /// <summary>Moves <paramref name="blend"/> toward 1 while sprinting forward and toward 0 otherwise, without overshooting.</summary>
    public static float EaseSprintFov(float blend, bool sprinting, float deltaSeconds)
    {
        float target = sprinting ? 1 : 0;
        return blend + (target - blend) * Math.Clamp(deltaSeconds * SprintFovRate, 0, 1);
    }

    /// <summary>Field of view and mouse-look multiplier while zoomed.</summary>
    public const float ZoomFactor = 0.25f;

    /// <summary>Underwater fog color at full daylight.</summary>
    public static readonly System.Numerics.Vector3 UnderwaterColor = new(0.08f, 0.22f, 0.45f);
    /// <summary>Underwater visibility in blocks.</summary>
    public const float UnderwaterFogEnd = 24f;
    /// <summary>Fog color inside lava; it glows, so daylight does not dim it.</summary>
    public static readonly System.Numerics.Vector3 InLavaColor = new(0.85f, 0.28f, 0.04f);
    /// <summary>Visibility inside lava in blocks.</summary>
    public const float InLavaFogEnd = 3f;

    public void Clear()
    {
        var sky = TimeOfDay is { } time ? DayCycle.SkyColor(time) : DayCycle.DaySky;
        float daylight = TimeOfDay is { } t ? DayCycle.Light(t) : 1;
        if (CameraInWater) sky = UnderwaterColor * daylight;
        float overcast = CameraInLava ? 1 : 1 - RainDarkening * Math.Clamp(RainIntensity, 0, 1);
        if (CameraInLava) sky = InLavaColor;
        sky *= overcast;
        daylight *= overcast;
        if (Lightning > 0 && !CameraInLava && !CameraInWater)
        {
            sky = System.Numerics.Vector3.Lerp(sky, LightningSky, 0.6f * Lightning);
            daylight += (1 - daylight) * 0.75f * Lightning;
        }
        _gl.ClearColor(sky.X, sky.Y, sky.Z, 1f);
        foreach (var shader in new[] { _terrainshader, _fluidShader })
            if (shader != null) { shader.FogColor = sky; shader.Daylight = daylight; }
        // The world uses reversed depth until the end of Render.
        DepthConvention.BeginWorld(_gl);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
    }
    
    public void Dispose()
    {
        if (_disposed) return;
        // Game owns the texture, EngineContext owns chunks, and StateManager owns GL.
        _terrainshader.Dispose();
        _lightWays.Dispose();
        _fluidShader?.Dispose();
        _sky?.Dispose();
        _highlight?.Dispose();
        _grass?.Dispose();
        foreach (var pass in _passes) pass.Dispose();
        _passes.Clear();
        _disposed = true;
    }
    
    public void FramebufferResize(Vector2D<int> size)
    {
        _gl.Viewport(size);
        _camera.AspectRatio = (float)size.X / size.Y;
    }
}
