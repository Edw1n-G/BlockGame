using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Core.Vegetation.Growth;
using EdwinCraft.Graphics;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Textures;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.Windowing;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.States;

/// <summary>
/// Tree workbench without a world: <c>EdwinCraft --tree-shot file.png [--size WxH] [--detail n] [--seed n]</c> draws
/// every species (one row each) at growth stages from sapling to old, with the player figure beside each tree for scale,
/// writes the picture and exits. <c>--trees</c> shows the same rows live with wind, reloading the species files when
/// they change (Esc quits). With <c>--growth</c> it shows the species that have growth rules instead, three rows each: grown
/// in the open, with three branches cut when full-grown, and felled.
/// </summary>
public sealed class TreePreview(IWindow window, TreePreview.PreviewOptions options) : IStates
{
    public sealed record PreviewOptions(string? ShotPath, int Width, int Height, int Detail, uint Seed, bool Growth, float Crowding);

    /// <summary>Growth stages shown left to right.</summary>
    public static readonly float[] Stages = [0.03f, 0.15f, 0.35f, 0.6f, 1f, 1.5f];
    private const float NarrowSpacing = 15f;

    private Gpu _gpu = null!;
    private HdrPostProcess _hdr = null!;
    // Empty here, but the shaders read them.
    private LightWaysTexture? _lightWays;
    private LightGridTexture? _lightGrid;
    private TextureArray? _blockTextures;
    private TreeRenderer? _trees;
    private CharacterRenderer? _characters;
    private CharacterAnimator? _player;
    private readonly List<(TreeBatchMesh Mesh, float Height, float Spacing)> _rows = [];
    private int _frames;
    private float _time;
    private DateTime _lastWrite;
    private double _checkIn;

    /// <summary>What the command line asks for; null when it is no tree preview.</summary>
    public static PreviewOptions? Parse(string[] args)
    {
        int shot = Array.IndexOf(args, "--tree-shot");
        if (!args.Contains("--trees") && shot < 0) return null;
        string? path = shot >= 0 && shot + 1 < args.Length ? Path.GetFullPath(args[shot + 1]) : null;
        int width = 2000, height = 1500;
        if (Value(args, "--size")?.Split('x') is [var w, var h] && int.TryParse(w, out int pw) && int.TryParse(h, out int ph))
            (width, height) = (pw, ph);
        int detail = int.TryParse(Value(args, "--detail"), out int d) ? d : 0;
        uint seed = uint.TryParse(Value(args, "--seed"), out uint s) ? s : 7;
        float crowding = float.TryParse(Value(args, "--crowding"), System.Globalization.CultureInfo.InvariantCulture, out float c) ? Math.Clamp(c, 0, 1) : 0;
        return new(path, width, height, detail, seed, args.Contains("--growth"), crowding);
    }

    private static string? Value(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public void Enter(Gpu gpu, IInputContext inputContext, InputManager inputManager, StateManager manager)
    {
        _gpu = gpu;
        _hdr = new HdrPostProcess(gpu);
        _lightWays = new LightWaysTexture(gpu);
        _lightGrid = new LightGridTexture(gpu);
        var registry = new BlockRegistry();
        _blockTextures = BlockTextureLoader.Load(gpu, registry);
        _trees = new TreeRenderer(gpu, registry);
        _characters = new CharacterRenderer(gpu);
        inputManager.UnlockMouse();
        window.Size = new Vector2D<int>(options.Width, options.Height);
        var models = CharacterModel.LoadContent();
        if (models.TryGetValue(CharacterModel.PlayerName, out var model))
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
        foreach (var (mesh, _, _) in _rows) _trees!.Delete(mesh);
        _rows.Clear();
        _lastWrite = LastWrite();
        string folder = SpeciesFolder();
        var species = Directory.GetFiles(folder, "*.json").Order(StringComparer.Ordinal)
            .Select(f => TreeSpecies.Parse(Path.GetFileNameWithoutExtension(f), File.ReadAllText(f))).ToList();
        int detail = options.Detail;
        foreach (var s in species)
        {
            if (!options.Growth) AddRow(s.Name, detail, Stages.Select(stage => TreeSkeleton.Grow(s, options.Seed, stage)).ToList(), NarrowSpacing);
            else if (s.Growth is { } rules) AddGrowthRows(s, rules, detail);
        }
    }

    private void AddGrowthRows(TreeSpecies species, GrowthRules rules, int detail)
    {
        uint seed = options.Seed;
        float crowding = options.Crowding, spacing = species.Height * 1.05f;
        int full = rules.Seasons;
        AddRow(species.Name + " grown", detail, new[] { 0.08f, 0.2f, 0.4f, 0.65f, 1, 1.8f }
            .Select(stage => GrowingTree.After(species, seed, (int)(full * stage), crowding: crowding).Skeleton()).ToList(), spacing);

        int[] later = [0, 2, 6, 14, 30];
        var whole = GrowingTree.After(species, seed, full, crowding: crowding).Skeleton();
        var cuts = whole.Branches.Where(b => b.Level == 1 && !b.Dead).OrderByDescending(b => b.Radii[0]).Take(3).Select(b => new GrowthEvent(full, b.Key)).ToList();
        AddRow(species.Name + " cut", detail, [whole, .. later.Select(t => GrowingTree.After(species, seed, full + t, cuts, crowding).Skeleton())], spacing);
        AddRow(species.Name + " felled", detail, [whole, .. later.Select(t => GrowingTree.After(species, seed, full + t, [new GrowthEvent(full, 0, 0.9f)], crowding).Skeleton())], spacing);
    }

    private void AddRow(string name, int detail, IReadOnlyList<TreeSkeleton> trees, float spacing)
    {
        var vertices = new List<TreeVertex>();
        var indices = new List<uint>();
        float tallest = 0;
        var line = new List<string>();
        for (int i = 0; i < trees.Count; i++)
        {
            var skeleton = trees[i];
            tallest = MathF.Max(tallest, skeleton.Height);
            TreeMesher.Build([new TreeMeshInput(skeleton, new Vector3(i * spacing, 0, 0), (ushort)i)], detail, vertices, indices);
            line.Add($"{skeleton.Maturity:0.##}: {skeleton.Height:0.0} m, {skeleton.Trunk.Radii[1] * 2:0.00} m trunk, {TreeMesher.TriangleCount(skeleton, detail)} tris");
        }
        Console.WriteLine($"[Trees] {name}: " + string.Join(" | ", line));
        if (_trees!.Upload(Vector3.Zero, vertices, indices) is { } mesh) _rows.Add((mesh, tallest, spacing));
    }

    public void Update(double delta)
    {
        _time += (float)delta;
        if (options.ShotPath != null) return;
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
        _hdr.Begin();
        Draw();
        _hdr.End(glow: false);
        if (options.ShotPath is { } path && ++_frames >= 2) // The first frame may still hold window setup garbage on some drivers.
        {
            Save(path);
            window.Close();
        }
    }

    private void Draw()
    {
        var size = window.FramebufferSize;
        _gpu.Clear(new(HdrPostProcess.ToLinear(new Vector3(0.55f, 0.7f, 0.86f)), 1));
        if (_rows.Count == 0 || _trees == null) return;
        int rowHeight = size.Y / _rows.Count;
        for (int row = 0; row < _rows.Count; row++)
        {
            _gpu.SetArea(0, row * rowHeight, (uint)size.X, (uint)rowHeight);
            float spacing = _rows[row].Spacing, width = (Stages.Length - 1) * spacing + 12 + (spacing - NarrowSpacing) * 2;
            float aspect = (float)size.X / rowHeight;
            float fov = MathF.PI / 7;
            float fitHeight = MathF.Max(_rows[row].Height * 1.08f, width / aspect);
            float distance = fitHeight / 2 / MathF.Tan(fov / 2);
            var center = new Vector3((Stages.Length - 1) * spacing / 2, fitHeight / 2 - 0.5f, 0);
            var eye = center + new Vector3(0, fitHeight * 0.05f, distance);
            var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
            var projection = DepthConvention.Reverse(Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, 0.5f, distance * 3));
            _trees.Draw([(_rows[row].Mesh, Matrix4x4.Identity)], eye, view, projection, SceneLight.Day, Vector3.Zero, 0, 0,
                options.ShotPath != null ? 0 : _time, 1, null);
            if (_player != null && _characters != null)
            {
                var draws = new List<CharacterDraw>();
                for (int i = 0; i < Stages.Length; i++)
                    draws.Add(new CharacterDraw(_player.Model, new Vector3(i * spacing + MathF.Max(3f, spacing * 0.17f), 0, 1.5f), -0.4f, _player.Pose));
                _characters.Draw(draws, eye, view, projection, SceneLight.Day, Vector3.Zero, 0, 0);
            }
        }
    }

    private void Save(string path)
    {
        var screen = _gpu.Screen;
        var (width, height) = ((int)screen.Width, (int)screen.Height);
        byte[] pixels = _gpu.ReadPixels(screen);
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, PngWriter.Encode(pixels, width, height));
        Console.WriteLine($"[Trees] Wrote {path}");
    }

    public void FramebufferResize(Vector2D<int> newSize) { }

    public bool TryExit()
    {
        _hdr.Dispose();
        _lightWays?.Dispose();
        _lightWays = null;
        _lightGrid?.Dispose();
        _lightGrid = null;
        foreach (var (mesh, _, _) in _rows) _trees?.Delete(mesh);
        _rows.Clear();
        _trees?.Dispose();
        _blockTextures?.Dispose();
        _characters?.Dispose();
        return true;
    }
}
