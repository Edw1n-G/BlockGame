namespace EdwinCraft.Core.Blocks;

/// <summary>
/// What a block turns into by itself (<c>properties.becomes</c>): a plant grows, dough bakes. It takes
/// <paramref name="Seconds"/> on top of a block tagged <paramref name="Over"/>, less where that block has a higher
/// <c>pace</c>; on anything else the block stays as it is. With <paramref name="Near"/> it also needs a block with that tag close by. See <see cref="Rules.SlowChanges"/>.
/// </summary>
public sealed record SlowChange(ushort Into, float Seconds, string Over, string? Near = null);

/// <summary>
/// What a block gives to a player who uses it with <paramref name="Into"/> in the hand (<c>properties.gives</c>): that is
/// used up for <paramref name="Block"/>, and the block turns into <paramref name="Leaves"/>.
/// </summary>
public sealed record BlockGift(ushort Block, ushort Into, ushort Leaves);

/// <summary>Something a broken block gives (<c>properties.drops</c>): with this chance, 1 to <paramref name="Count"/> of a block.</summary>
public sealed record BlockDrop(ushort Block, int Count, float Chance);
