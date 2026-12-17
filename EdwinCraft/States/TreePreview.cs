using System.Numerics;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Window;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;

namespace EdwinCraft.States;

/// <summary>
/// Tree workbench without a world: <c>EdwinCraft --tree-shot file.png [--size WxH] [--detail n] [--seed n]</c> draws
/// every species (one row each) at growth stages from sapling to old, with the player figure beside each tree for scale,
/// writes the picture and exits. <c>--trees</c> shows the same rows live with wind, reloading the species files when
/// they change (Esc quits).
/// </summary>
public sealed class TreePreview : IStates
{
    public sealed record PreviewOptions(string? ShotPath, int Width, int Height, int Detail, uint Seed);

    public static PreviewOptions? Options { get; private set; }

    /// <summary>Growth stages shown left to right.</summary>
    public static readonly float[] Stages = [0.03f, 0.15f, 0.35f, 0.6f, 1f, 1.5f];
    private const float Spacing = 15f;

    private GL _gl = null!;
    private TreeRenderer? _trees;
    private CharacterRenderer? _characters;
    private CharacterAnimator? _player;
    private readonly List<(TreeBatchMesh Mesh, float Height)> _rows = [];
    private int _frames;
    private float _time;
    private DateTime _lastWrite;
    private double _checkIn;

    public static bool Handle(string[] args)
    {
        int shot = Array.IndexOf(args, "--tree-shot");
        if (!args.Contains("--trees") && shot < 0) return false;
        string? path = shot >= 0 && shot + 1 < args.Length ? Path.GetFullPath(args[shot + 1]) : null;
        int width = 2000, height = 1500;
        if (Value(args, "--size")?.Split('x') is [var w, var h] && int.TryParse(w, out int pw) && int.TryParse(h, out int ph))
            (width, height) = (pw, ph);
        int detail = int.TryParse(Value(args, "--detail"), out int d) ? d : 0;
        uint seed = uint.TryParse(Value(args, "--seed"), out uint s) ? s : 7;
        Options = new(path, width, height, detail, seed);
        return true;
    }

    private static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public void Enter(GL gl, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {
        _gl = gl;
        _trees = new TreeRenderer(gl);
        _characters = new CharacterRenderer(gl);
        inputManager.UnlockMouse();
        if (Options is { } o) WindowSetup.Window.Size = new Vector2D<int>(o.Width, o.Height);
        var models = CharacterCast.LoadModels();
        if (models.TryGetValue(CharacterCast.PlayerModelName, out var model))
        {
            _player = new CharacterAnimator(model);
            _player.Play("idle");
            _player.Update(0.3f);
        }
        Build();
    }

    private string SpeciesFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string source = Path.Combine(dir.FullName, "EdwinCraft", "Content", "Core", TreeSpecies.Folder);
            if (Directory.Exists(source)) return source;
        }
        return Path.Combine(EdwinCraft.Core.Blocks.BlockRegistry.ResolveContentRoot(), "Core", TreeSpecies.Folder);
    }

    private DateTime LastWrite() => Directory.Exists(SpeciesFolder())
        ? Directory.GetFiles(SpeciesFolder(), "*.json").Select(File.GetLastWriteTimeUtc).DefaultIfEmpty().Max() : default;

    private void Build()
    {
        foreach (var (mesh, _) in _rows) _trees!.Delete(mesh);
        _rows.Clear();
        _lastWrite = LastWrite();
        string folder = SpeciesFolder();
        var species = Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)
            .Select(f => TreeSpecies.Parse(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f))).ToList();
        int detail = Options?.Detail ?? 0;
        foreach (var s in species)
        {
            var vertices = new List<TreeVertex>();
            var indices = new List<uint>();
            float tallest = 0;
            var line = new List<string>();
            for (int i = 0; i < Stages.Length; i++)
            {
                var skeleton = TreeSkeleton.Grow(s, Options?.Seed ?? 7, Stages[i]);
                tallest = MathF.Max(tallest, skeleton.Height);
                TreeMesher.Build([new TreeMeshInput(skeleton, new Vector3(i * Spacing, 0, 0), (ushort)i)], detail, vertices, indices);
                line.Add($"{Stages[i]:0.##}: {skeleton.Height:0.0} m, {skeleton.Trunk.Radii[1] * 2:0.00} m trunk, {TreeMesher.TriangleCount(skeleton, detail)} tris");
            }
            Console.WriteLine($"[Trees] {s.Name}: " + string.Join(" | ", line));
            if (_trees!.Upload(Vector3.Zero, vertices, indices) is { } mesh) _rows.Add((mesh, tallest));
        }
    }

    public void Update(double delta)
    {
        _time += (float)delta;
        if (Options?.ShotPath != null) return;
        _checkIn -= delta;
        if (_checkIn <= 0)
        {
            _checkIn = 0.5;
            if (LastWrite() != _lastWrite)
            {
                try { Build(); }
                catch (Exception e) when (e is FormatException or System.Text.Json.JsonException or IOException) { Console.Error.WriteLine($"[Trees] {e.Message}"); }
            }
        }
    }

    public void Render(double delta)
    {
        var size = WindowSetup.Window.FramebufferSize;
        _gl.Enable(EnableCap.DepthTest);
        _gl.DepthFunc(DepthFunction.Less);
        _gl.Enable(EnableCap.CullFace);
        _gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);
        _gl.ClearColor(0.55f, 0.7f, 0.86f, 1);
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        if (_rows.Count == 0 || _trees == null) return;
        int rowHeight = size.Y / _rows.Count;
        float width = (Stages.Length - 1) * Spacing + 12;
        for (int row = 0; row < _rows.Count; row++)
        {
            _gl.Viewport(0, size.Y - (row + 1) * rowHeight, (uint)size.X, (uint)rowHeight);
            float aspect = (float)size.X / rowHeight;
            float fov = MathF.PI / 7;
            float fitHeight = MathF.Max(_rows[row].Height * 1.08f, width / aspect);
            float distance = fitHeight / 2 / MathF.Tan(fov / 2);
            var center = new Vector3((Stages.Length - 1) * Spacing / 2, fitHeight / 2 - 0.5f, 0);
            var eye = center + new Vector3(0, fitHeight * 0.05f, distance);
            var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
            var projection = Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.5f, distance * 3);
            _trees.Draw([(_rows[row].Mesh, Matrix4x4.Identity)], eye, view, projection, 1, Vector3.Zero, 0, 0,
                Options?.ShotPath != null ? 0 : _time, 1, null);
            if (_player != null && _characters != null)
            {
                var draws = new List<CharacterDraw>();
                for (int i = 0; i < Stages.Length; i++)
                    draws.Add(new CharacterDraw(_player.Model, new Vector3(i * Spacing + 3f, 0, 1.5f), -0.4f, _player.Pose));
                _characters.Draw(draws, eye, view, projection, 1, Vector3.Zero, 0, 0);
            }
        }
        if (Options?.ShotPath is { } path && ++_frames >= 2)
        {
            Save(path, size.X, size.Y);
            WindowSetup.Window.Close();
        }
    }

    private unsafe void Save(string path, int width, int height)
    {
        byte[] pixels = new byte[width * height * 4];
        _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
        fixed (byte* data = pixels)
            _gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, data);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        PngWriter.FlipRows(pixels, width, height);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, PngWriter.Encode(pixels, width, height));
        Console.WriteLine($"[Trees] Wrote {path}");
    }

    public void FramebufferResize(Vector2D<int> newSize) => _gl.Viewport(newSize);

    public bool TryExit()
    {
        foreach (var (mesh, _) in _rows) _trees?.Delete(mesh);
        _rows.Clear();
        _trees?.Dispose();
        _characters?.Dispose();
        return true;
    }
}
