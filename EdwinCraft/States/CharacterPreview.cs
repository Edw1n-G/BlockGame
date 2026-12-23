using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Window;
using Silk.NET.Input;
using Silk.NET.Maths;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.States;

/// <summary>
/// Character workbench (<c>EdwinCraft --characters</c>): every model in Content/Core/Characters on a turntable, reloaded
/// whenever a file is saved, so a character can be edited in a text editor with the result in view.
/// A/D turn, W/S zoom, G plays the next clip, Esc quits. With <c>--character-shot file.png</c> it instead renders
/// every model from four sides into one image and exits (for documentation and checks without a world).
/// </summary>
public sealed class CharacterPreview : IStates
{
    /// <summary>Set from the command line before the window opens; null when the game starts normally.</summary>
    public static PreviewOptions? Options { get; internal set; }

    public sealed record PreviewOptions(string? ShotPath, string Clip, float Time, int Width, int Height, float LookY = 0.92f, float Distance = 2.6f, string? Only = null);

    /// <summary>Clips G cycles through; a model without one plays idle.</summary>
    public static readonly string[] ClipOrder = ["idle", "walk", "run", "fall", "swim", "fly"];

    private Gpu _gpu = null!;
    private HdrPostProcess _hdr = null!;
    // Empty here, but the shaders read them.
    private LightWaysTexture? _lightWays;
    private LightGridTexture? _lightGrid;
    private InputManager _input = null!;
    private CharacterRenderer? _renderer;
    private string _directory = "";
    private List<(string Name, CharacterAnimator Animator)> _cast = [];
    private DateTime _lastWrite;
    private double _checkIn;
    private float _turn, _distance = 4.2f;
    private int _clip;
    private int _frames;

    /// <summary>Parses <c>--characters</c> / <c>--character-shot path [--clip name] [--time s] [--size WxH] [--only name] [--look-y y] [--distance d]</c>; false when absent.</summary>
    public static bool Handle(string[] args)
    {
        int shot = Array.IndexOf(args, "--character-shot");
        if (!args.Contains("--characters") && shot < 0) return false;
        string? path = shot >= 0 && shot + 1 < args.Length ? Path.GetFullPath(args[shot + 1]) : null;
        string clip = Value(args, "--clip") ?? "idle";
        float time = float.TryParse(Value(args, "--time"), System.Globalization.CultureInfo.InvariantCulture, out float t) ? t : 0.3f;
        int width = 1600, height = 1200;
        if (Value(args, "--size")?.Split('x') is [var w, var h] && int.TryParse(w, out int pw) && int.TryParse(h, out int ph))
            (width, height) = (pw, ph);
        float lookY = float.TryParse(Value(args, "--look-y"), System.Globalization.CultureInfo.InvariantCulture, out float y) ? y : 0.92f;
        float distance = float.TryParse(Value(args, "--distance"), System.Globalization.CultureInfo.InvariantCulture, out float d) ? d : 2.6f;
        Options = new(path, clip, time, width, height, lookY, distance, Value(args, "--only"));
        return true;
    }

    private static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    /// <summary>The source folder when running from a checkout (so edits show without a rebuild), else the copied one.</summary>
    internal static string FindCharacterFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string source = Path.Combine(dir.FullName, "EdwinCraft", "Content", "Core", CharacterModel.Folder);
            if (Directory.Exists(source)) return source;
        }
        return Path.Combine(EdwinCraft.Core.Blocks.BlockRegistry.ResolveContentRoot(), "Core", CharacterModel.Folder);
    }

    public void Enter(Gpu gpu, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {
        _gpu = gpu;
        _hdr = new HdrPostProcess(gpu);
        _lightWays = new LightWaysTexture(gpu);
        _lightGrid = new LightGridTexture(gpu);
        _input = inputManager;
        _renderer = new CharacterRenderer(gpu);
        _directory = FindCharacterFolder();
        inputManager.UnlockMouse();
        inputManager.SetActionBindings(Actions.ToggleWalkMode, () => { _clip = (_clip + 1) % ClipOrder.Length; Play(); });
        if (Options is { } o) WindowSetup.Window.Size = new Vector2D<int>(o.Width, o.Height);
        if (Options?.ShotPath == null) Console.WriteLine($"[Characters] Watching {_directory}. A/D turn, W/S zoom, G next clip, Esc quits.");
        _clip = Math.Max(0, Array.IndexOf(ClipOrder, Options?.Clip ?? "idle"));
        Reload();
    }

    private void Reload()
    {
        _lastWrite = LastWrite();
        try
        {
            var models = CharacterModel.LoadDirectory(_directory);
            _renderer?.ClearMeshes();
            _cast = models.Where(m => Options?.Only == null || m.Key == Options.Only).OrderBy(m => m.Key == CharacterModel.PlayerName ? "" : m.Key, StringComparer.Ordinal)
                .Select(m => (m.Key, new CharacterAnimator(m.Value))).ToList();
            Play();
            foreach (var (name, animator) in _cast)
                Console.WriteLine($"[Characters] {name}: {animator.Model.Parts.Count} parts, {CharacterMesh.TriangleCount(animator.Model)} triangles");
        }
        catch (Exception e) when (e is FormatException or IOException)
        {
            Console.Error.WriteLine($"[Characters] {e.Message}");
        }
    }

    private DateTime LastWrite() => Directory.Exists(_directory)
        ? Directory.GetFiles(_directory, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            .Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max()
        : default;

    private void Play()
    {
        foreach (var (_, animator) in _cast) animator.Play(ClipOrder[_clip], "idle");
        if (Options?.ShotPath == null) Console.WriteLine($"[Characters] Clip: {ClipOrder[_clip]}");
    }

    public void Update(double delta)
    {
        float dt = (float)delta;
        if (Options?.ShotPath != null) return;
        if (_input.IsActionPressed(Actions.Left)) _turn -= dt * 2;
        if (_input.IsActionPressed(Actions.Right)) _turn += dt * 2;
        if (_input.IsActionPressed(Actions.Forward)) _distance = Math.Max(1.2f, _distance - dt * 3);
        if (_input.IsActionPressed(Actions.Backward)) _distance = Math.Min(12f, _distance + dt * 3);
        _turn += dt * 0.4f;
        foreach (var (_, animator) in _cast) animator.Update(dt, animator.Clip?.Speed ?? 0);
        _checkIn -= delta;
        if (_checkIn <= 0)
        {
            _checkIn = 0.5;
            if (LastWrite() != _lastWrite) Reload();
        }
    }

    public void Render(double delta)
    {
        _hdr.Begin();
        Draw();
        _hdr.End(glow: false);
        if (Options?.ShotPath is { } path && ++_frames >= 2) // The first frame may still hold window setup garbage on some drivers.
        {
            Save(path);
            WindowSetup.Window.Close();
        }
    }

    private void Draw()
    {
        var size = WindowSetup.Window.FramebufferSize;
        _gpu.Clear(new(HdrPostProcess.ToLinear(new Vector3(0.11f, 0.12f, 0.16f)), 1));
        if (_cast.Count == 0 || _renderer == null) return;

        if (Options?.ShotPath != null)
        {
            // Rows of models, columns front, three-quarter, side and back.
            float[] yaws = [0, -MathF.PI * 0.25f, -MathF.PI * 0.5f, MathF.PI];
            int cellW = size.X / yaws.Length, cellH = size.Y / _cast.Count;
            for (int row = 0; row < _cast.Count; row++)
            {
                var animator = _cast[row].Animator;
                animator.Play(Options.Clip, "idle");
                animator.Seek(Options.Time);
                for (int col = 0; col < yaws.Length; col++)
                {
                    _gpu.SetArea(col * cellW, row * cellH, (uint)cellW, (uint)cellH);
                    DrawOne(animator, yaws[col], Options.Distance, Options.LookY, (float)cellW / cellH);
                }
            }
            return;
        }

        // Turntable: models side by side.
        float spacing = 1.4f;
        var draws = new List<CharacterDraw>();
        for (int i = 0; i < _cast.Count; i++)
        {
            var a = _cast[i].Animator;
            draws.Add(new CharacterDraw(a.Model, new Vector3((i - (_cast.Count - 1) / 2f) * spacing, 0, 0), _turn, a.Pose));
        }
        float distance = _distance + (_cast.Count - 1) * spacing * 0.6f;
        var eye = new Vector3(0, 1.3f, distance);
        var view = Matrix4x4.CreateLookAt(eye, new Vector3(0, 0.9f, 0), Vector3.UnitY);
        var projection = DepthConvention.Reverse(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4, (float)size.X / Math.Max(1, size.Y), 0.05f, 100f));
        _renderer.Draw(draws, eye, view, projection, SceneLight.Day, Vector3.Zero, 0, 0);
    }

    private void DrawOne(CharacterAnimator animator, float yaw, float distance, float lookY, float aspect)
    {
        var eye = new Vector3(0, lookY + distance * 0.07f, distance);
        var view = Matrix4x4.CreateLookAt(eye, new Vector3(0, lookY, 0), Vector3.UnitY);
        var projection = DepthConvention.Reverse(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4.5f, aspect, 0.05f, 100f));
        _renderer!.Draw([new CharacterDraw(animator.Model, Vector3.Zero, yaw, animator.Pose)], eye, view, projection, SceneLight.Day, Vector3.Zero, 0, 0);
    }

    private void Save(string path)
    {
        var screen = _gpu.Screen;
        var (width, height) = ((int)screen.Width, (int)screen.Height);
        byte[] pixels = _gpu.ReadPixels(screen);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, PngWriter.Encode(pixels, width, height));
        Console.WriteLine($"[Characters] Wrote {path}");
    }

    public void FramebufferResize(Vector2D<int> newSize) { }

    public bool TryExit()
    {
        _hdr.Dispose();
        _lightWays?.Dispose();
        _lightWays = null;
        _lightGrid?.Dispose();
        _lightGrid = null;
        _renderer?.Dispose();
        _renderer = null;
        return true;
    }
}
