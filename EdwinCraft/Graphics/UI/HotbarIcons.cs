using EdwinCraft.Core.Blocks;
using Egui;
using StbImageSharp;

namespace EdwinCraft.Graphics.UI;

/// <summary>Builds and caches isometric block icons as Egui textures for the hotbar.</summary>
internal sealed class HotbarIcons
{
    /// <summary>Icon edge in pixels; drawn 1:1 so the nearest-sampled texels stay crisp.</summary>
    public const int Size = 40;

    private readonly Dictionary<ushort, TextureId?> _icons = new();
    private readonly Dictionary<string, RgbaImage> _textures = new();

    /// <summary>Returns the icon texture for a block, creating it on first use; null when its textures cannot be read.</summary>
    public TextureId? Get(Context ctx, BlockRegistry registry, ushort blockId)
    {
        if (_icons.TryGetValue(blockId, out var cached)) return cached;
        TextureId? id = null;
        try
        {
            var icon = Render(registry, blockId);
            var colors = new Color32[icon.Width * icon.Height];
            for (int i = 0; i < colors.Length; i++)
            {
                byte a = icon.Pixels[i * 4 + 3];
                colors[i] = Color32.FromRgbaUnmultiplied(icon.Pixels[i * 4], icon.Pixels[i * 4 + 1], icon.Pixels[i * 4 + 2], a);
            }
            var image = new ColorImage(new((nuint)icon.Width, (nuint)icon.Height), [.. colors]);
            var handle = ctx.LoadTexture($"hotbar-icon-{blockId}", new ImageData.Color(image), TextureOptions.Nearest);
            _keepAlive.Add(handle);
            id = Egui.Load.SizedTexture.FromHandle(handle).Id;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ArgumentException)
        {
            Console.WriteLine($"Hotbar icon for block {blockId} failed: {e.Message}");
        }
        _icons[blockId] = id;
        return id;
    }

    // Egui frees a texture when its handle is collected, so the handles live as long as the cache.
    private readonly List<TextureHandle> _keepAlive = new();

    private RgbaImage Render(BlockRegistry registry, ushort blockId)
    {
        var paths = registry.TexturePaths;
        RgbaImage Face(int face) => Load(paths[registry.Get(blockId, face)]);
        if (registry.IsDoor(blockId)) return BlockIcon.RenderFlat(Size, Face(BlockRegistry.Front), 0.5f);
        if (!registry.CanStand(blockId)) return BlockIcon.RenderFlat(Size, Face(BlockRegistry.Front), 1);
        return BlockIcon.Render(Size, Face(BlockRegistry.Top), Face(BlockRegistry.Front), Face(BlockRegistry.Right),
            shape: registry.ShapeOf(blockId));
    }

    private RgbaImage Load(string path)
    {
        if (_textures.TryGetValue(path, out var image)) return image;
        var result = ImageResult.FromMemory(File.ReadAllBytes(path), ColorComponents.RedGreenBlueAlpha);
        return _textures[path] = new RgbaImage(result.Width, result.Height, result.Data);
    }
}
