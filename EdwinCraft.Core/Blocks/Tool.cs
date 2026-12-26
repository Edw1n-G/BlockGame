namespace EdwinCraft.Core.Blocks;

/// <summary>
/// A pickaxe, an axe or a shovel (block file <c>properties.tool</c>). It has an ID like a block, so it is crafted, carried,
/// put into chests and saved like one, but it never stands in the world. It works from its equipment place (<see cref="Player.Toolbox"/>): blocks tagged
/// <c>tag:mineable_&lt;kind&gt;</c> break <see cref="Speed"/> times as fast. It breaks after <see cref="Uses"/> blocks (0: never).
/// </summary>
public sealed record Tool(ushort Id, string Kind, float Speed, int Uses = 0)
{
    /// <summary>Tag of the blocks it is made for.</summary>
    public string MineableTag { get; } = "tag:mineable_" + Kind;

    internal static Tool From(ushort id, BlockDefinitionLoader.ToolFile file, string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(file.Kind) || !float.IsFinite(file.Speed) || file.Speed <= 1 || file.Uses < 0)
            throw new InvalidDataException($"{sourcePath}: \"tool\" needs a \"kind\" and a \"speed\" above 1, and no negative \"uses\".");
        return new Tool(id, file.Kind.Trim().ToLowerInvariant(), file.Speed, file.Uses);
    }
}
