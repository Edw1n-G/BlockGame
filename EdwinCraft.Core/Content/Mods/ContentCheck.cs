using System.Buffers.Binary;
using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Content.Mods;

/// <summary>Reads everything a world will need, so that a mistake in a mod shows before the game starts and not as a crash in it.</summary>
public static class ContentCheck
{
    /// <summary>Throws when something in the content is wrong. The content must be the one in use (<see cref="ContentFolders.UseMods"/> sees to that).</summary>
    public static void Run(ContentSet content)
    {
        CheckPictures(content);
        // A server has no such files.
        if (content.Named(UiLook.Kind, UiLook.FileName).Any()) CheckLook(content);
        var registry = new BlockRegistry();
        registry.InitializeHeadless(ContentFolders.Root);
        foreach (string role in new[] { BlockRoles.Dirt, BlockRoles.Grass, BlockRoles.Stone, BlockRoles.Snow }) registry.RequireRoleBlock(role);
        Player.Crafting.Load(ContentFolders.Root);
        Player.Smelting.Load(registry);
        Cartography.MapPaints.Load(registry);
        Player.Goals.Load(registry);
        Societies.SocietyRules.Load(registry);
        Terrain.Structures.StructureDefinition.Load(ContentFolders.Root);
        Terrain.Caverns.CavernDefinition.Load(ContentFolders.Root);
        Terrain.Labyrinths.LabyrinthDefinition.Load(ContentFolders.Root);
        Terrain.Generation.BiomeSurfaceDefinition.Load(ContentFolders.Root);
        foreach (var file in Characters.CharacterModel.ContentFiles()) file.Read(text => Characters.CharacterModel.Parse(text, file.Name, Path.GetDirectoryName(file.Path)));
        foreach (var file in content.Files(Vegetation.TreeSpecies.Folder)) file.Read(text => Vegetation.TreeSpecies.Parse(file.Name, text));
    }

    private static void CheckLook(ContentSet content)
    {
        var look = UiLook.Load(content);
        foreach (string picture in UiLook.Pictures.Select(name => UiLook.PictureOf(content, name)))
            if (SizeOf(picture) == null) throw new InvalidDataException($"{picture} is no PNG picture");
        foreach (string font in look.Fonts.All.Select(name => UiLook.FontOf(content, name)))
        {
            Span<byte> head = stackalloc byte[4];
            using var stream = File.OpenRead(font);
            stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            if (!head.SequenceEqual(TrueType) && !head.SequenceEqual("OTTO"u8)) throw new InvalidDataException($"{font} is no TrueType or OpenType font");
        }
    }

    private static ReadOnlySpan<byte> TrueType => [0, 1, 0, 0];

    // All block pictures go into one texture array and their maps into others beside it, so they must have one size.
    private static void CheckPictures(ContentSet content)
    {
        (int, int)? size = null;
        foreach (var file in content.Files("Textures", ".png").Concat(content.Files(Blocks.TextureMaps.Folder, ".png")))
        {
            var found = SizeOf(file.Path) ?? throw new InvalidDataException($"{file.Path} is no PNG picture");
            size ??= found;
            if (found != size) throw new InvalidDataException($"{file.Path} is {found.Width}x{found.Height}, but block pictures are {size.Value.Item1}x{size.Value.Item2}");
        }
    }

    private static (int Width, int Height)? SizeOf(string path)
    {
        Span<byte> head = stackalloc byte[24];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && head[..8].SequenceEqual(Signature)
            ? (BinaryPrimitives.ReadInt32BigEndian(head[16..]), BinaryPrimitives.ReadInt32BigEndian(head[20..])) : null;
    }

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
}
