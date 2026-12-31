using EdwinCraft.Core.Content.Mods;

namespace EdwinCraft.Core.Blocks;

/// <summary>
/// The material maps of a block texture, as files; null for each it does not have. They lie in <c>Materials</c> and are named
/// after the texture: <c>stone_normal.png</c>, <c>stone_height.png</c> and <c>stone_specular.png</c> belong to
/// <c>Textures/stone.png</c>. A texture without any is a plain one.
/// </summary>
/// <param name="Normal">Which way each texel faces (OpenGL style: green points up).</param>
/// <param name="Height">White lies at the face of the block, black an eighth of a block below it.</param>
/// <param name="Specular">Red: how smooth; green: how much of a metal.</param>
internal readonly record struct TextureMaps(string? Normal, string? Height, string? Specular)
{
    public const string Folder = "Materials";

    /// <summary>
    /// The maps of each picture. Maps only count when they come from the same pack as the picture: a mod that replaces the
    /// picture of a block does not get the bumps of the old one.
    /// </summary>
    internal static TextureMaps[] Find(ContentSet content, IReadOnlyList<(string TextureId, ContentFile File)> pictures)
    {
        var layers = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < pictures.Count; i++) layers.TryAdd(pictures[i].TextureId, i);
        var maps = new TextureMaps[pictures.Count];
        foreach (var file in content.Files(Folder, ".png"))
        {
            string name = file.Name.ToLowerInvariant();
            int split = name.LastIndexOf('_');
            string texture = $"{file.Namespace}:{(split < 0 ? name : name[..split])}", kind = name[(split + 1)..];
            if (!layers.TryGetValue(texture, out int layer)) throw new InvalidDataException($"{file.Path} belongs to no texture: there is no '{texture}'");
            bool counts = file.Source == pictures[layer].File.Source;
            ref var of = ref maps[layer];
            switch (kind)
            {
                case "normal": if (counts) of = of with { Normal = file.Path }; break;
                case "height": if (counts) of = of with { Height = file.Path }; break;
                case "specular": if (counts) of = of with { Specular = file.Path }; break;
                default: throw new InvalidDataException($"{file.Path}: a material map ends with _normal, _height or _specular");
            }
        }
        return maps;
    }
}
