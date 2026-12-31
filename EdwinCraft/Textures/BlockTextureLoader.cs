using EdwinCraft.Core.Blocks;
using EdwinCraft.Graphics.Vulkan;

namespace EdwinCraft.Textures;

internal static class BlockTextureLoader
{
    public static TextureArray Load(Gpu gpu, BlockRegistry registry, string contentRoot = "Content")
    {
        string root = BlockRegistry.ResolveContentRoot(contentRoot);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Content root not found: {Path.GetFullPath(root)}");

        registry.InitializeHeadless(root);
        if (registry.TexturePaths.Count == 0)
            throw new InvalidDataException($"No textures found under '{root}/<namespace>/Textures'.");

        return new TextureArray(gpu, registry.TexturePaths, registry.LayerGlow(), registry.LayerMaterials(), registry.TextureMaps);
    }
}
