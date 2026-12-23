namespace EdwinCraft.Core.Blocks;

/// <summary>
/// What a block turns into by itself (<c>properties.becomes</c>): a plant grows, dough bakes. It takes
/// <paramref name="Seconds"/> on top of a block tagged <paramref name="Over"/>, less where that block has a higher
/// <c>pace</c>; on anything else the block stays as it is. See <see cref="Rules.SlowChanges"/>.
/// </summary>
public sealed record SlowChange(ushort Into, float Seconds, string Over);

/// <summary>Something a broken block gives (<c>properties.drops</c>): with this chance, 1 to <paramref name="Count"/> of a block.</summary>
public sealed record BlockDrop(ushort Block, int Count, float Chance);
