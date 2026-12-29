using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Core.Player;

/// <summary>A stack that lies on the ground or falls.</summary>
public sealed class LooseItem
{
    public required ushort Item { get; init; }
    public int Count { get; internal set; }
    /// <summary>The middle of its underside.</summary>
    public Vector3 Position { get; internal set; }
    public Vector3 Velocity { get; internal set; }
    /// <summary>Seconds since it was dropped.</summary>
    public float Age { get; internal set; }
    /// <summary>Whether it is picked up by walking over it; a thrown one only after the player was away from it, or after a while.</summary>
    public bool Ready { get; internal set; }
}

/// <summary>A loose stack on disk, by name.</summary>
public sealed record SavedLooseItem(float X, float Y, float Z, string Item, int Count);

/// <summary>
/// The things that lie around in the world because an inventory was full or somebody threw them away: they fall, lie on
/// blocks, and go back into an inventory with room. Pure logic; the caller passes what it knows of the world.
/// </summary>
/// <param name="groundAt">How high a block fills its cell from below, 0 for one that does not stop anything; null while its chunk is not loaded.</param>
/// <param name="isFluid">Whether things sink slowly in a cell.</param>
/// <param name="current">What fluid carries them with at a place, in blocks per second along X and Z.</param>
public sealed class LooseItems(Func<int, int, int, float?> groundAt, Func<int, int, int, bool> isFluid, Func<Vector3, Vector2>? current = null)
{
    /// <summary>More than this many stacks are not kept: the oldest one goes.</summary>
    public const int Most = 500;
    /// <summary>How near the player's feet have to come, in blocks.</summary>
    public const float Reach = 1.4f;
    /// <summary>After so many seconds a thrown stack comes back too, for one that a wall stopped at the player's feet.</summary>
    public const float ThrownSeconds = 10;
    private const float Away = Reach + 0.8f, MergeDistance = 1, Gravity = 20, MaxFall = 30, MaxSink = 1.5f, ReachUp = 2;
    // Below any ground.
    private const float Bottom = -4096;

    private readonly List<LooseItem> _items = [];
    // Things of a mod that is gone, for the next save.
    private readonly List<SavedLooseItem> _lost = [];

    public IReadOnlyList<LooseItem> All => _items;

    /// <param name="thrown">Deliberately: it does not come back at once.</param>
    public void Drop(ItemStack stack, Vector3 from, Vector3 velocity, bool thrown)
    {
        if (stack.IsEmpty) return;
        if (_items.Count >= Most) _items.RemoveAt(0);
        _items.Add(new LooseItem { Item = stack.Item, Count = stack.Count, Position = WorldWrap.Position(from), Velocity = velocity, Ready = !thrown });
    }

    public void Step(float seconds)
    {
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            item.Age += seconds;
            Move(item, seconds);
            if (item.Position.Y < Bottom || item.Velocity == Vector3.Zero && Merge(item)) _items.RemoveAt(i);
        }
    }

    /// <summary>Puts what lies near the feet into an inventory, as far as there is room; returns how many items that were.</summary>
    public int PickUp(Vector3 feet, Inventory into)
    {
        int taken = 0;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            var offset = WorldWrap.NearestImage(item.Position, feet) - feet;
            float distance = new Vector2(offset.X, offset.Z).Length();
            if (!item.Ready)
            {
                if (distance > Away || item.Age > ThrownSeconds) item.Ready = true;
                continue;
            }
            if (distance > Reach || offset.Y < -Reach || offset.Y > ReachUp) continue;
            int amount = into.Fill(item.Item, item.Count);
            taken += amount;
            if ((item.Count -= amount) == 0) _items.RemoveAt(i);
        }
        return taken;
    }

    private void Move(LooseItem item, float seconds)
    {
        var at = item.Position;
        // Nobody knows yet whether there is ground.
        if (Ground(at) is not { } here) return;
        var velocity = item.Velocity;
        float floor = MathF.Floor(at.Y);
        if (here > 0 && at.Y < floor + here)
        {
            // Something was built where it lies.
            item.Position = at with { Y = floor + here };
            item.Velocity = Vector3.Zero;
            return;
        }
        bool sinks = isFluid((int)MathF.Floor(at.X), (int)floor, (int)MathF.Floor(at.Z));
        velocity.Y = MathF.Max(velocity.Y - Gravity * seconds, sinks ? -MaxSink : -MaxFall);
        var drift = sinks && current != null ? current(at) : Vector2.Zero;
        var aside = at + new Vector3(velocity.X + drift.X, 0, velocity.Z + drift.Y) * seconds;
        if (Ground(aside) is not { } beside) return;
        if (beside > 0 && at.Y < MathF.Floor(at.Y) + beside) (velocity.X, velocity.Z) = (0, 0);
        else at = aside;

        float to = at.Y + velocity.Y * seconds;
        // Cell by cell, so that nothing falls through a floor.
        for (float cell = MathF.Floor(at.Y); cell >= MathF.Floor(to) && velocity.Y <= 0; cell--)
        {
            if (Ground(at with { Y = cell }) is not { } height) return;
            if (height <= 0 || to > cell + height) continue;
            to = cell + height;
            velocity = Vector3.Zero;
            break;
        }
        if (velocity.Y > 0 && Ground(at with { Y = to }) is not 0) (to, velocity.Y) = (at.Y, 0);
        item.Position = WorldWrap.Position(at with { Y = to });
        item.Velocity = velocity;
    }

    private float? Ground(Vector3 at) => groundAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z));

    // One stack instead of many that lie in a heap.
    private bool Merge(LooseItem item)
    {
        foreach (var other in _items)
        {
            if (other == item || other.Item != item.Item || other.Ready != item.Ready || other.Velocity != Vector3.Zero) continue;
            if (Vector3.Distance(WorldWrap.NearestImage(other.Position, item.Position), item.Position) > MergeDistance) continue;
            other.Count += item.Count;
            return true;
        }
        return false;
    }

    public List<SavedLooseItem> ToSaved(Func<ushort, string?> nameOf) =>
        [.. _items.Where(i => nameOf(i.Item) != null).Select(i => new SavedLooseItem(i.Position.X, i.Position.Y, i.Position.Z, nameOf(i.Item)!, i.Count)), .. _lost];

    /// <summary>Lays out what was saved; names nobody knows are kept for the next save, and what cannot be is left out.</summary>
    public void Load(IEnumerable<SavedLooseItem?> saved, Func<string, ushort?> idOf)
    {
        foreach (var item in saved)
        {
            if (item?.Item is not { Length: > 0 } name || item.Count <= 0 || !float.IsFinite(item.X + item.Y + item.Z)) continue;
            if (idOf(name) is not { } id) _lost.Add(item);
            else Drop(new ItemStack(id, item.Count), new Vector3(item.X, item.Y, item.Z), Vector3.Zero, thrown: false);
        }
    }
}
