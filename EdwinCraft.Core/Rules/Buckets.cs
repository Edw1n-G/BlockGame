using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;

namespace EdwinCraft.Core.Rules;

/// <summary>
/// Carries fluids around: an empty bucket takes the fluid it is pointed at, a full one pours it out again. Which buckets
/// there are is in the block files (<c>properties.bucket</c>). One bucket is one whole block of fluid, so a pond gets
/// smaller by it and a lake does not (<see cref="FluidFlow"/>).
/// </summary>
public sealed class Buckets(BlockRegistry registry, BlockRules rules, Func<int, int, int, ushort> getBlock)
{
    /// <summary>
    /// Uses the bucket in <paramref name="slot"/> on what the player aims at and swaps it for the full or the empty one.
    /// Returns the cell whose fluid changed, or null when nothing happened.
    /// </summary>
    /// <param name="fluidHit">What the player aims at when fluids count.</param>
    /// <param name="hit">What the player aims at through fluids.</param>
    public (int X, int Y, int Z)? Use(Inventory inventory, int slot, in BlockResult fluidHit, in BlockResult hit)
    {
        ushort item = inventory.Slots[slot].Item;
        if (registry.GetBucket(item) is { } full)
        {
            if (!hit.Hit || rules.PlacementAt(hit, full.Fluid) is not var (x, y, z, fluid)) return null;
            // Into the same fluid it would only be lost.
            if (getBlock(x, y, z) == fluid || !Exchange(inventory, slot, item, full.Empty)) return null;
            rules.Place(x, y, z, fluid);
            return (x, y, z);
        }
        if (!fluidHit.Hit) return null;
        var (fx, fy, fz) = (fluidHit.HitPosition.X, fluidHit.HitPosition.Y, fluidHit.HitPosition.Z);
        ushort filled = registry.FilledBucket(item, getBlock(fx, fy, fz));
        if (filled == 0 || !Exchange(inventory, slot, item, filled)) return null;
        rules.Break(fx, fy, fz);
        return (fx, fy, fz);
    }

    // The other bucket takes the place of the last one of a stack, else it goes where there is room; without room nothing changes.
    private static bool Exchange(Inventory inventory, int slot, ushort from, ushort to)
    {
        int before = inventory.Count(to);
        if (!inventory.TryTake(from, preferred: slot)) return false;
        if (inventory.Add(to, preferred: slot) > before) return true;
        inventory.Add(from, preferred: slot);
        return false;
    }
}
