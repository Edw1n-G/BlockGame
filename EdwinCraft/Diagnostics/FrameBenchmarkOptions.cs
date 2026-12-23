using EdwinCraft.Core.Diagnostics;
using System.Globalization;
using EdwinCraft.Core.Player;
using EdwinCraft.Player;
using EdwinCraft.Core.Settings;

namespace EdwinCraft.Diagnostics;

public sealed record FrameBenchmarkOptions(int RenderDistance, double Duration, string Script, string Output, int Repeats, string World = "checkerboard", int[]? Sweep = null, int FrameCapHz = 500, int VerticalRenderDistance = 15, string Mode = "Smoke", int ViewDistance = GameSettings.MaxViewDistance)
{
    public static FrameBenchmarkOptions Parse(string[] args)
    {
        int distance = 0, repeats = 3;
        bool explicitDistance = false;
        string world = "checkerboard", mode = "Smoke";
        int vertical = 15, view = GameSettings.MaxViewDistance;
        int[]? sweep = null;
        double duration = 30;
        int frameCap = 500;
        string script = ScriptedMovementInput.ScriptName;
        string output = BenchmarkOutput.DefaultDirectory();
        for (int i = 1; i < args.Length; i += 2)
        {
            if (i + 1 == args.Length) throw new ArgumentException($"Missing value for {args[i]}");
            string value = args[i+1];
            switch (args[i])
            {
                case "--mode": mode = value; break;
                case "--vertical-distance": vertical = int.Parse(value, CultureInfo.InvariantCulture); break;
                case "--view-distance": view = int.Parse(value, CultureInfo.InvariantCulture); break;
                case "--render-distance": distance = int.Parse(value, CultureInfo.InvariantCulture); explicitDistance = true; break;
                case "--frame-cap": frameCap = int.Parse(value, CultureInfo.InvariantCulture); break;
                case "--duration": duration = double.Parse(value, CultureInfo.InvariantCulture); break;
                case "--script": script = value; break;
                case "--output": output = Path.GetFullPath(value); break;
                case "--repeats": repeats = int.Parse(value, CultureInfo.InvariantCulture); break;
                case "--world": world = value; break;
                case "--sweep":
                    sweep = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                    break;
                default: throw new ArgumentException($"Unknown benchmark option {args[i]}");
            }
        }
        if (explicitDistance && sweep != null) throw new ArgumentException("Use either --render-distance or --sweep.");
        if (!explicitDistance && sweep == null)
            throw new ArgumentException("Specify --sweep <horizontal distances> or --render-distance <distance>; use a workload validated below the 500 FPS cap.");
        if (sweep != null)
        {
            if (sweep.Length == 0 || sweep.Distinct().Count() != sweep.Length || sweep.Any(d => d is < GameSettings.MinimumRenderDistance or > 60))
                throw new ArgumentException("--sweep needs distinct horizontal render distances between 5 and 60.");
            distance = sweep[0];
        }
        if (frameCap < 1 || frameCap > 500) throw new ArgumentException("Benchmark frame cap must be between 1 and 500 Hz");
        if (mode is not ("Smoke" or "Measure") || mode == "Measure" && duration < 30) throw new ArgumentException("Use Smoke for short checks; Measure requires at least 30 seconds");
        if (vertical is < 5 or > 60) throw new ArgumentException("Vertical distance must be 5..60");
        if (view is < GameSettings.MinViewDistance or > GameSettings.MaxViewDistance) throw new ArgumentException("View distance must be 512..8192 blocks (landscape only).");
        if (world is not ("terrain" or "checkerboard" or Landscape)) throw new ArgumentException("World must be terrain, checkerboard or landscape.");
        if (distance is < GameSettings.MinimumRenderDistance or > 60 || !double.IsFinite(duration) || duration is < 1 or > 600 || repeats is < 1 or > 20)
            throw new ArgumentException("Render distance: 5..60, duration: 1..600 seconds, repeats: 1..20.");
        if (script != ScriptedMovementInput.ScriptName) throw new ArgumentException($"Unknown script '{script}'. Available: fly-sweep");
        BenchmarkOutput.Validate(output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new ArgumentException("Output directory must be new or empty.");
        return new(distance, duration, script, output, repeats, world, sweep, frameCap, vertical, mode, view);
    }

    /// <summary>
    /// The world as it is played: default terrain with caves, trees, water and the far-terrain levels, seen at a flat
    /// angle in a 1920x1080 window. The other worlds have no far terrain and look steeply down.
    /// </summary>
    public const string Landscape = "landscape";
    public float PitchDegrees => World == Landscape ? -12 : ScriptedMovementInput.StartPitchDegrees;
    public (int Width, int Height) WindowSize => World == Landscape ? (1920, 1080) : (800, 600);

    public GameSettings Settings()
    {
        if (FrameCapHz is < 1 or > 500) throw new ArgumentException("Benchmark frame cap must be between 1 and 500 Hz");
        // Everything that depends on wall-clock time or chance stays off, so repeats draw the same scene.
        if (World == Landscape) return new()
        {
            RenderDistance = RenderDistance, VerticalRenderDistance = VerticalRenderDistance,
            ViewDistance = ViewDistance, MapSize = 600, Seed = 1, VSync = false, FrameRate = FrameCapHz, Antialiasing = 2, PlayerMoveSpeed = 32,
            DayNight = false, Clouds = false, Weather = false, Npcs = false, NodeEditorLink = false, Sound = false, Music = false
        };
        return new()
        {
            RenderDistance = RenderDistance, VerticalRenderDistance = VerticalRenderDistance,
            Worldtype = World == "checkerboard" ? "Ag@BBABA==" : new GameSettings().Worldtype,
            MapSize = Math.Max(100, (int)Math.Ceiling(Duration * 32 / 16) + RenderDistance + 2),
            Seed = 1, VSync = false, FrameRate = FrameCapHz, Antialiasing = 2, PlayerMoveSpeed = 32,
            // Fog, trees, water, the LOD ring, the day cycle, see-through water, the sky gradient, rain and grass blades were added after the frame baseline; keep the measured scene identical.
            Fog = false, Trees = false, Caves = false, Ores = false, Lava = false, Structures = false, Landmarks = false, Caverns = false, Biomes = false, MoreBiomes = false, Water = false, Lod = false, DayNight = false, SeeThroughWater = false, SkyGradient = false, Clouds = false, GrassDistance = 0, ShadowDistance = 0, Glow = false, Shine = false, RetroLook = false, NodeEditorLink = false, Weather = false, Sound = false, Music = false, Npcs = false
        };
    }
}
