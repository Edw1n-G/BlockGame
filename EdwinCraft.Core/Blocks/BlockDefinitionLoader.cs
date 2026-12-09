using EdwinCraft.Core.Engine;
using System.Text.Json;

namespace EdwinCraft.Core.Blocks;

/// <summary>Queries the active engine's block registry, with a fallback registry when no context is active.</summary>
public static class BlockDefinitionLoader
{
    internal sealed class BlockFile
    {
        public string? Name { get; set; }
        public List<string>? Tags { get; set; }
        public BlockTextureFaces? Textures { get; set; }
        public BlockProperties? Properties { get; set; }
    }

    internal sealed class BlockProperties
    {
        public float Hardness { get; set; } = 1;
        public float LightEmission { get; set; }
    }

    internal sealed class BlockTextureFaces
    {
        public string? Top { get; set; }
        public string? Bottom { get; set; }
        public string? Front { get; set; }
        public string? Back { get; set; }
        public string? Left { get; set; }
        public string? Right { get; set; }
        public string? Sides { get; set; }
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static (List<(string BlockId, string FullPath, BlockFile Data)> Blocks,
        List<(string TextureId, string FullPath)> Textures) Load(string root)
    {
        var blockFiles = new List<(string Id, string FullPath)>();
        var textures = new List<(string TextureId, string FullPath)>();
        foreach (string namespaceDir in Directory.EnumerateDirectories(root))
        {
            string namespaceName = Path.GetFileName(namespaceDir).ToLowerInvariant();
            string blocksDir = Path.Combine(namespaceDir, "Blocks");
            if (Directory.Exists(blocksDir))
            {
                foreach (string file in Directory.EnumerateFiles(blocksDir, "*.json", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                    blockFiles.Add(($"{namespaceName}:{name}", file));
                }
            }

            string textureDir = Path.Combine(namespaceDir, "Textures");
            if (Directory.Exists(textureDir))
            {
                foreach (string file in Directory.EnumerateFiles(textureDir, "*.png", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
                    textures.Add(($"{namespaceName}:{name}", file));
                }
            }
        }

        blockFiles.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        textures.Sort((a, b) => string.CompareOrdinal(a.TextureId, b.TextureId));

        var blocks = new List<(string BlockId, string FullPath, BlockFile Data)>();
        foreach (var (blockId, fullPath) in blockFiles)
        {
            var data = JsonSerializer.Deserialize<BlockFile>(File.ReadAllText(fullPath), JsonOptions);
            if (data?.Textures is null)
                throw new InvalidDataException($"Blockdatei ohne gültige 'textures': {fullPath}");
            blocks.Add((blockId, fullPath, data));
        }
        return (blocks, textures);
    }

    private static BlockRegistry? _defaultRegistry;

    public static BlockRegistry Current =>
        EngineContext.Current?.BlockRegistry ?? (_defaultRegistry ??= CreateDefaultRegistry());

    private static BlockRegistry CreateDefaultRegistry()
    {
        var registry = new BlockRegistry();
        if (System.IO.Directory.Exists("Content"))
        {
            try
            {
                registry.InitializeHeadless("Content");
            }
            catch
            {
                // Keep the fallback available when content is incomplete.
            }
        }
        return registry;
    }

    public const int Top = BlockRegistry.Top;
    
    public const int Bottom = BlockRegistry.Bottom;
    
    public const int Front = BlockRegistry.Front;
    
    public const int Back = BlockRegistry.Back;
    
    public const int Left = BlockRegistry.Left;
    
    public const int Right = BlockRegistry.Right;

    public static ushort Air => 0;

    public static void InitializeHeadless(string contentRoot = "Content")
    {
        Current.InitializeHeadless(contentRoot);
    }

    public static void Reset()
    {
        Current.Reset();
    }

    public static ushort Get(int blockId, int faceIndex)
    {
        return Current.Get(blockId, faceIndex);
    }

    public static ushort GetBlockId(string blockName)
    {
        return Current.GetBlockId(blockName);
    }

    public static bool HasTag(ushort blockId, string tag)
    {
        return Current.HasTag(blockId, tag);
    }

    public static IReadOnlyCollection<ushort> GetByTag(string tag)
    {
        return Current.GetByTag(tag);
    }
}