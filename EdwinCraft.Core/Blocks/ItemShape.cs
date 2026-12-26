namespace EdwinCraft.Core.Blocks;

/// <summary>
/// The room an item takes in a backpack or a chest, in cells, and how many of it lie in one stack (block file
/// <c>properties.item</c>). Without an entry a tool takes 2 × 2 cells and does not stack; everything else is one cell with 100.
/// </summary>
public readonly record struct ItemShape(int Width, int Height, int Stack)
{
    /// <summary>The largest an item can be, so that it fits every grid.</summary>
    public const int MaxEdge = 5;
    public const int DefaultStack = 100;

    internal static ItemShape From(BlockDefinitionLoader.ItemFile? file, bool isTool, string sourcePath)
    {
        int edge = isTool ? 2 : 1;
        var shape = new ItemShape(file?.Width ?? edge, file?.Height ?? edge, file?.Stack ?? (isTool ? 1 : DefaultStack));
        return shape is { Width: >= 1 and <= MaxEdge, Height: >= 1 and <= MaxEdge, Stack: >= 1 and <= Player.Inventory.MaxCount } ? shape
            : throw new InvalidDataException($"{sourcePath}: \"item\" needs a \"width\" and a \"height\" of 1 to {MaxEdge} and a \"stack\" of 1 to {Player.Inventory.MaxCount}.");
    }
}
