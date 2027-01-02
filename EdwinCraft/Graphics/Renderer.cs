using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Blocks.Models;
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
using EdwinCraft.Diagnostics;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;
using Silk.NET.Vulkan;

namespace EdwinCraft.Graphics;

/// <summary>Uploads and draws chunk meshes. All GPU operations must run on the main thread.</summary>
public class Renderer : IDisposable
{
    private Gpu _gpu = null!;

    private ShaderManager _terrainshader = null!;
    // Same shaders built with FLUID_DITHER: water drawn see-through. Null when there is no fluid block.
    private ShaderManager? _fluidShader;
    private ShaderManager _activeShader = null!;
    private Sky? _sky;
    private readonly System.Diagnostics.Stopwatch _cloudClock = System.Diagnostics.Stopwatch.StartNew();
    private TextureArray _terrainTexture = null!;
    private Camera _camera = null!;
    private bool _disposed;
    
    public ChunkProvider ChunkProvider { get; set; }
    private ChunkMeshFactory _meshes = null!; // Set in Setup.
    private long _nextMemoryQuery;
    private BlockHighlight? _highlight;
    private GrassRenderer? _grass;
    private GpuBuffer _blockModels = null!;
    private SunShadows? _shadows; // Null without a card that can trace rays.
    private readonly SceneLight _light = new() { Carried = Graphics.CarriedLights.Create() };
    /// <summary>Debug view (F9): terrain is drawn as triangle edges, so face and chunk structure show.</summary>
    public bool Wireframe { get; set; }
    /// <summary>Debug view: outlines the chunk the camera is in.</summary>
    public bool ChunkBorders { get; set; }
    /// <summary>Debug view (F4): terrain tinted by LOD level, smooth-terrain skirts in magenta.</summary>
    public bool LodColors { get; set; }
    /// <summary>Low-poly characters (player figure, NPCs) to draw after the terrain.</summary>

    /// <summary>Rain strength in [0, 1]; darkens the sky and the terrain light.</summary>
    public float RainIntensity { get; set; }
    /// <summary>Whether the sky draws its own clouds; false on a planet, whose clouds hang at a real height (<see cref="Passes.CloudPass"/>).</summary>
    public bool FlatClouds { get; set; } = true;
    /// <summary>What hides the distance; null for a clear view.</summary>
    public Haze? Haze { get; set; }
    /// <summary>How far terrain is drawn, in blocks; 0 before the first picture.</summary>
    public float ViewEnd { get; private set; }
    /// <summary>How much full rain darkens sky and light.</summary>
    public const float RainDarkening = 0.35f;
    // What is lost of the daylight, of the sky and of the direct sun in the far lands of a planet.
    private const float GloomDarkening = 0.3f, GloomSky = 0.5f, GloomSun = 0.7f;
    // What one sees far away in the deep world, where the sky would be, and how bright the faint light there is.
    private static readonly System.Numerics.Vector3 DeepColor = new(0.035f, 0.10f, 0.115f);
    private const float DeepGlow = 0.42f;
    // The sky there is left with this colour.
    private static readonly System.Numerics.Vector3 GloomTint = new(0.8f, 0.9f, 1.15f);
    /// <summary>Light of a lightning flash in [0, 1]; brightens the sky and the terrain light.</summary>
    public float Lightning { get; set; }
    private static readonly System.Numerics.Vector3 LightningSky = new(0.72f, 0.77f, 0.95f);
    /// <summary>Block-break debris to draw after the terrain; null draws none.</summary>
    private readonly List<EdwinCraft.Graphics.Passes.IRenderPass> _passes = [];

    /// <summary>The graphics card, for features that create their own render passes.</summary>
    public Gpu Gpu => _gpu;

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

    private MapTexture _current = null!, _meadow = null!;

    public Renderer(ChunkProvider chunkProvider)
    {
        ChunkProvider = chunkProvider;
    }
    
    /// <param name="current">How the rivers and lakes of the world move.</param>
    public void Setup(Camera camera, Gpu gpu, TextureArray terrainTexture, BlockRegistry registry, PlanetCurrent? current = null, PlanetMeadows? meadows = null)
    {
        _gpu = gpu;
        _meshes = (ChunkMeshFactory)ChunkProvider.GpuMeshFactory!;
        _meshes.UpdateBudget(gpu.Memory.AvailableBytes());
        _nextMemoryQuery = 0;
        _camera = camera;
        _lightWays = new LightWaysTexture(gpu);
        _lightGrid = new LightGridTexture(gpu);
        _terrainshader = new ShaderManager(gpu, "shader.vert", "shader.frag");
        _activeShader = _terrainshader;
        _current = MapTexture.Of(gpu, "uCurrent", Format.R8G8SNorm, current is null ? [default] : current.Values);
        _meadow = MapTexture.Of(gpu, "uMeadow", Format.R8Unorm, meadows is null ? [PlanetMeadows.Elsewhere] : meadows.Growth);
        float fluid = registry.FluidId != 0 ? registry.Get(registry.FluidId, BlockDefinitionLoader.Top) : -1;
        if (registry.FluidId != 0)
            _fluidShader = new ShaderManager(gpu, "shader.vert", "shader.frag", ["FLUID_DITHER"]);
        // Tinted top textures come from the block files ("tint": "leaves", "blades"); -1 leaves the shader's tint off.
        ushort leavesId = registry.FirstWithTint("leaves");
        var tops = registry.GrassTops();
        var grass = GrassRenderer.Tops(tops);
        var looks = GrassRenderer.Looks(tops);
        float leaves = leavesId != 0 ? registry.Get(leavesId, BlockDefinitionLoader.Top) : -1;
        // Moving textures ("scroll" / "wobble" in block files: water, lava).
        var animations = registry.TextureAnimations().Take(ShaderManager.MaxTextureAnimations)
            .Select(a => new System.Numerics.Vector4(a.Layer, a.Scroll.X, a.Scroll.Y, a.Wobble)).ToArray();
        foreach (var shader in new[] { _terrainshader, _fluidShader })
            if (shader != null) { shader.FluidLayer = fluid; shader.Grass = grass; shader.Blades = looks; shader.LeavesLayer = leaves; shader.TextureAnimations = animations; }
        _blockModels = GpuBuffer.From(gpu, registry.Models.Any ? registry.Models.Words : new uint[BlockModels.WordsPerQuad]);
        _highlight = new BlockHighlight(gpu);
        if (tops.Count > 0) _grass = new GrassRenderer(gpu, _meshes, grass, looks);
        _sky = new Sky(gpu);
        if (gpu.Rays != null) _shadows = new SunShadows(gpu, _meshes, registry.Models);
        _terrainTexture = terrainTexture;
    }

    /// <summary>Up to where block models are drawn with all their details with the default field of view, in blocks.</summary>
    private const float ModelDetailDistance = 16;

    /// <summary>Smallest far plane; the far terrain levels push it out to their fog end.</summary>
    public const float MinFarPlane = 1500f;

    /// <summary>Far plane for a fog end: the fogged-out terrain behind it never needs depth.</summary>
    internal static float FarPlaneFor(float fogEnd) => Math.Max(MinFarPlane, fogEnd + 256f);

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
            if (!_meshes.CanUpload(chunk.RecordCount, MeshUse.Edit))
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
            if (!_meshes.CanUpload(chunk.RecordCount, use))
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
    /// <summary>Told where the parts of the picture begin and end; null measures nothing.</summary>
    internal GpuPartTimer? PartTimer { get; set; }

    /// <summary>Loads the far terrain this renderer asks for; <see cref="UpdateFarTerrain"/> hands it the requests.</summary>
    internal LodStreamer? FarTerrain { get; set; }
    /// <summary>Whether the latest known frame had all its far terrain.</summary>
    internal bool FarTerrainSettled => FarTerrain is not { } streamer || streamer.Settled && _meshes.Culler.ResultFrames > 0;
    private LodTree? _nearTree;

    /// <summary>
    /// Loads and unloads far terrain by what the last drawn frames were missing, as the GPU reported it.
    /// </summary>
    internal void UpdateFarTerrain() => FarTerrain?.Update(_camera.Position, _meshes.Culler.Requests);

    /// <summary>
    /// Main-thread time per frame for mesh uploads. Small enough that a burst of new chunks (crossing a
    /// chunk border, fast flight) cannot push a 144 Hz frame (6.9 ms) past its swap; the queue drains
    /// over the next frames instead. It was 5 ms, counted from the start of the frame.
    /// </summary>
    public const double UploadBudgetMilliseconds = 2.0;
    /// <summary>Part of it that far terrain gets while nearby terrain still fills the rest.</summary>
    private const double FarUploadMilliseconds = 0.5;

    /// <summary>Uploads meshes within <see cref="UploadBudgetMilliseconds"/>, draws visible chunks, and disposes retired meshes.</summary>
    public void Render()
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        if (startTimestamp >= _nextMemoryQuery)
        {
            _meshes.UpdateBudget(_gpu.Memory.AvailableBytes());
            _nextMemoryQuery = startTimestamp + Stopwatch.Frequency;
        }
        
        var settings = ChunkProvider.Settings;
        // End fog half a chunk inside the selection so the outermost ring never pops in visibly.
        _activeShader = settings.SeeThroughWater && _fluidShader != null ? _fluidShader : _terrainshader;
        FarTerrain?.RefreshTree();
        // The LOD tree loads terrain up to its view distance.
        float terrainEnd = Math.Max(FarTerrain?.Tree.ViewDistance ?? 0, FogEndFor(settings.RenderDistance));
        _activeShader.GrassRadius = _grass != null && !CameraInLava ? GrassRadius(settings.GrassDistance, settings.RenderDistance) : 0;
        _activeShader.FogEnd = CameraInLava ? InLavaFogEnd : CameraInWater ? UnderwaterFogEnd : Haze is { Deep: > 0.5f } deep ? Math.Min(deep.End, DeepEnd) : !settings.Fog ? 0 : Math.Min(Haze?.End ?? terrainEnd, terrainEnd);
        ViewEnd = terrainEnd;
        // Depth must reach the whole loaded terrain (far LOD levels reach thousands of blocks).
        float far = FarPlaneFor(terrainEnd);
        _camera.farPlane = far;
        if (ViewCamera is { } view) view.farPlane = far;
        _activeShader.LodColors = LodColors;
        // Wrapped hourly so the float keeps its precision in long sessions (moving textures jump once an hour).
        _activeShader.AnimationTime = (float)(_cloudClock.Elapsed.TotalSeconds % 3600);
        _activeShader.Wind = GrassRenderer.WindFor(RainIntensity);
        _activeShader.Shader.SetBuffer(4, _blockModels);
        _activeShader.FieldOfView = settings.FieldOfView * (Zoomed ? ZoomFactor : 1 + SprintFovBoost * SprintFovBlend);
        // A narrower view shows them larger.
        _meshes.Culler.ModelDetailDistance = ModelDetailDistance * GameSettings.DefaultFieldOfView / _activeShader.FieldOfView;
        Frustum frustum = _activeShader.Use(_camera, ViewCamera);
        float time = TimeOfDay ?? 0.5f;
        var zenith = System.Numerics.Vector3.Lerp(DayCycle.ZenithColor(time) * (1 - RainDarkening * Math.Clamp(RainIntensity, 0, 1)), LightningSky, 0.5f * Lightning);
        // Inside a cloud the sky above is as white as the land.
        if (Haze is { } haze) zenith = System.Numerics.Vector3.Lerp(Gloomy(Grayed(zenith, haze.Gray), haze.Gloom), _activeShader.FogColor, Math.Max(haze.InCloud, haze.Deep));
        // Seen from inside a fluid nothing mirrors the sky.
        _light.Shine = settings.Shine && !CameraInWater && !CameraInLava;
        _light.SunShine = SceneLight.SunShineAt(time, RainIntensity) * (1 - GloomSun * (Haze?.Gloom ?? 0)) * (1 - (Haze?.Deep ?? 0));
        (_light.Glow, _light.Sky) = (DeepGlow * (Haze?.Deep ?? 0), Haze?.Sky ?? 1);
        _light.SunDirection = DayCycle.SunDirection(time);
        _light.SkyZenith = zenith;
        if (settings.SkyGradient && _sky != null && Haze is not { Deep: > 0.5f } && !CameraInWater && !CameraInLava)
        {
            float cover = settings.Clouds && FlatClouds ? Clouds.Cover(RainIntensity) : 0;
            var cloudColor = System.Numerics.Vector3.Lerp(_activeShader.FogColor, System.Numerics.Vector3.One * _light.Daylight, 0.7f);
            using var skyPart = _gpu.Measure("Sky");
            _sky.Angle = DayCycle.SkyAngle(time);
            _sky.MoonPhase = MoonPhase;
            _sky.Draw(_activeShader.View, _activeShader.Projection, _activeShader.FogColor,
                zenith, _light.SunDirection, DayCycle.Night(time),
                cover, Clouds.Offset(_cloudClock.Elapsed.TotalSeconds), cloudColor);
        }
        _activeShader.BindTexture(_terrainTexture);

        // Edited chunks first and all of them, so a broken or placed block shows the frame its mesh is ready
        // and an edit on a chunk border updates both chunks together. The streaming budget starts after them.
        var uploads = _gpu.Measure("Upload chunks");
        bool uploadsBlocked = !UploadAll(ChunkProvider.UrgentUploadQueue);
        long uploadsStart = Stopwatch.GetTimestamp();
        long deadline = uploadsStart + (long)(UploadBudgetMilliseconds / 1000.0 * Stopwatch.Frequency);
        // Nearby terrain first; far terrain gets what is left of the budget, but never nothing.
        if (!uploadsBlocked)
        {
            UploadWithin(ChunkProvider.UploadQueue, deadline, MeshUse.Near);
            long farDeadline = Stopwatch.GetTimestamp() + (long)(FarUploadMilliseconds / 1000.0 * Stopwatch.Frequency);
            UploadWithin(ChunkProvider.FarUploadQueue, Math.Max(deadline, farDeadline), MeshUse.Far);
        }
        uploads.Dispose();
        // The uploads made room for the next meshes: a loading world need not wait for the next update.
        ChunkProvider.RequestMeshes();

        var coverage = Coverage;
        var target = _gpu.Target;
        var culler = _meshes.Culler;
        using (_gpu.Measure("Update node table")) culler.Sync(ChunkProvider, FarTerrain?.Tree ?? (_nearTree ??= new LodTree(settings)), _camera.GetChunkCoord(_camera.Position));
        var origin = _activeShader.Origin;
        _light.SetCarried(CarriedLights, origin);
        using (_gpu.Measure("Light grid")) _lightGrid.Update(ChunkProvider, culler.Changes, _camera.Position, origin, _light);
        bool shadows = _shadows != null && settings.SunShadows;
        if (shadows) PartTimer?.Start(GpuPart.Shadows);
        using (_gpu.Measure("Shadow scene")) _shadows?.Update(ChunkProvider, culler, _camera.Position, settings.SunShadows ? ChunkRayShapes.ReachOf(FarTerrain?.Tree, settings.RenderDistance) : 0, origin,
            _passes.OfType<IShadowCaster>(), _light, time, RainIntensity);
        if (shadows) PartTimer?.Stop(GpuPart.Shadows);
        _light.SetOn(_activeShader.Shader);
        // What hides terrain is seen from the player, so the debug views draw without it.
        LodCuller.Target? occlusion = ViewCamera != null || Wireframe ? null
            : new(_activeShader.View * _activeShader.Projection, target.Width, target.Height);
        PartTimer?.Start(GpuPart.Terrain);
        using (_gpu.Measure("Terrain")) _meshes.Render(frustum, _camera.Position, occlusion, _activeShader.Shader, DrawState.World with { Wireframe = Wireframe });
        PartTimer?.Stop(GpuPart.Terrain);
        if (coverage?.Due() == true) CountCoverage(coverage, frustum);
        coverage?.Work(culler.FrameCommands, culler.FrameFaces);

        if (_grass != null && _activeShader.GrassRadius > 0)
        {
            PartTimer?.Start(GpuPart.Grass);
            using (_gpu.Measure("Grass")) _grass.Draw(ChunkProvider, frustum, _camera.Position, _activeShader, _light, _terrainTexture,
                _activeShader.GrassRadius, (int)target.Height, RainIntensity, culler.Objects);
            PartTimer?.Stop(GpuPart.Grass);
        }

        if (_passes.Count > 0)
        {
            var frame = new EdwinCraft.Graphics.Passes.FrameContext(_activeShader.View, _activeShader.Projection, origin,
                (ViewCamera ?? _camera).Position, _light, _activeShader.FogColor,
                _activeShader.FogEnd * ShaderManager.FogStartFraction, _activeShader.FogEnd, (int)target.Height,
                (int)_gpu.Screen.Height, CameraInWater, _terrainTexture, frustum, _camera.Position,
                culler.Objects, _blockModels);
            PartTimer?.Start(GpuPart.Objects);
            using (_gpu.Measure("Objects"))
                foreach (var pass in _passes)
                    using (_gpu.Measure(pass.GetType().Name)) pass.Draw(frame);
            PartTimer?.Stop(GpuPart.Objects);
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
    }

    /// <summary>Counts resident and visible chunks of the benchmark's target region.</summary>
    private void CountCoverage(EdwinCraft.Diagnostics.FrameCoverage coverage, in Frustum frustum)
    {
        coverage.Reset();
        System.Numerics.Vector3? wrapReference = WorldWrap.Enabled ? _camera.Position : null;
        foreach (var chunk in ChunkProvider.GetRenderSnapshot())
            if (coverage.Visit(chunk.ChunkPosition) && !chunk.IsEmpty && frustum.IsInFrustum(chunk.ChunkPosition, wrapReference))
                coverage.Submit(true);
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
    private LightGridTexture _lightGrid = null!; // Set in Setup.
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

    // Smooth levels know nothing of the deep world, so the view must end before them.
    private float DeepEnd => FarTerrain?.Tree is { } tree && tree.Top >= GameSettings.FirstSmoothLodLevel ? tree.RefineDistances[GameSettings.FirstSmoothLodLevel] * 0.95f : float.MaxValue;

    // The same brightness without the color.
    private static System.Numerics.Vector3 Grayed(System.Numerics.Vector3 color, float part) =>
        System.Numerics.Vector3.Lerp(color, new(0.3f * color.X + 0.5f * color.Y + 0.2f * color.Z), part);

    private static System.Numerics.Vector3 Gloomy(System.Numerics.Vector3 sky, float gloom) =>
        gloom <= 0 ? sky : System.Numerics.Vector3.Lerp(sky, Grayed(sky, 0.7f) * GloomTint * (1 - GloomSky), gloom);

    public void Clear()
    {
        var sky = TimeOfDay is { } time ? DayCycle.SkyColor(time) : DayCycle.DaySky;
        float daylight = TimeOfDay is { } t ? DayCycle.Light(t) : 1;
        if (CameraInWater) sky = UnderwaterColor * daylight;
        float overcast = CameraInLava ? 1 : 1 - RainDarkening * Math.Clamp(RainIntensity, 0, 1);
        if (CameraInLava) sky = InLavaColor;
        else if (!CameraInWater && Haze is { } haze) sky = System.Numerics.Vector3.Lerp(Gloomy(Grayed(sky, haze.Gray), haze.Gloom), new(0.86f * daylight), haze.InCloud);
        sky *= overcast;
        if (Haze is { Deep: > 0 } below && !CameraInLava) sky = System.Numerics.Vector3.Lerp(sky, CameraInWater ? UnderwaterColor * DeepGlow : DeepColor, below.Deep);
        daylight *= overcast * (CameraInLava ? 1 : 1 - GloomDarkening * (Haze?.Gloom ?? 0));
        if (Lightning > 0 && !CameraInLava && !CameraInWater)
        {
            sky = System.Numerics.Vector3.Lerp(sky, LightningSky, 0.6f * Lightning);
            daylight += (1 - daylight) * 0.75f * Lightning;
        }
        foreach (var shader in new[] { _terrainshader, _fluidShader })
            if (shader != null) shader.FogColor = sky;
        _light.Daylight = daylight;
        _gpu.Clear(new(HdrPostProcess.ToLinear(sky), 1));
    }
    
    public void Dispose()
    {
        if (_disposed) return;
        // Game owns the texture, EngineContext owns chunks, and StateManager owns the graphics card.
        _terrainshader.Dispose();
        _lightWays.Dispose();
        _lightGrid.Dispose();
        _current.Dispose();
        _meadow.Dispose();
        _fluidShader?.Dispose();
        _sky?.Dispose();
        _highlight?.Dispose();
        _grass?.Dispose();
        _blockModels?.Dispose();
        _shadows?.Dispose();
        foreach (var pass in _passes) pass.Dispose();
        _passes.Clear();
        _disposed = true;
    }
    
    public void FramebufferResize(Vector2D<int> size)
    {
        _camera.AspectRatio = (float)size.X / size.Y;
    }
}
