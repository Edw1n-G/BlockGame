using EdwinCraft.Core.Blocks;

namespace EdwinCraft.Core.Player;

/// <summary>What an <see cref="Inventory"/> has to know about items (see <see cref="BlockRegistry.ItemRules"/>).</summary>
/// <param name="ShapeOf">The cells an item takes and how many make a stack.</param>
/// <param name="FitsBar">Whether an item may lie on the bar; tools may not, they have places of their own.</param>
/// <param name="Places">The equipment places, by name: one for every kind of tool.</param>
/// <param name="PlaceOf">The place an item is worn at; null for what is not equipment.</param>
public sealed record ItemRules(Func<ushort, ItemShape> ShapeOf, Func<ushort, bool> FitsBar, IReadOnlyList<string> Places, Func<ushort, string?> PlaceOf)
{
    /// <summary>Every item takes one cell, stacks as high as possible and may lie everywhere.</summary>
    public static readonly ItemRules Plain = new(_ => new ItemShape(1, 1, Inventory.MaxCount), _ => true, [], _ => null);
}
