using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Selection;
using EdwinCraft.Core.Rules;
using System.Numerics;

namespace EdwinCraft.Player;

/// <summary>Owns the player camera, chunk-change events, and block interactions.</summary>
public class PlayerCharacter : IDisposable, IChunkFocus
{
    private ushort? _selectedBlockId;
    private InputManager? _input;

    private readonly World _world;
    private readonly Physics _physics;
    private readonly BlockRules _rules;
    private Buckets? _buckets;
    private Buckets Buckets => _buckets ??= new Buckets(Registry, _rules, GetBlock);

    public Camera Camera { get; }

    /// <summary>Present while walking; null while flying.</summary>
    public PlayerBody? Body { get; private set; }
    public bool IsWalking => Body != null;

    public event Action<ChunkCoord>? OnChunkChanged;
    private ChunkCoord _currentChunkCoord;

    /// <summary>Health, air and fall damage; only walking players take damage.</summary>
    public PlayerHealth Health { get; } = new();

    /// <summary>Where the player comes back after dying: above the bed they last slept in, or the world's start position.</summary>
    public Vector3 SpawnPoint => Bed is { } bed ? BedSpawn(bed) : StartPoint;

    /// <summary>The world's start position, used while the player has no bed.</summary>
    public Vector3 StartPoint { get; }

    /// <summary>The bed block the player last slept in (their respawn point), or null.</summary>
    public (int X, int Y, int Z)? Bed { get; private set; }

    /// <summary>Raised after the player died and was put back at <see cref="SpawnPoint"/>.</summary>
    public event Action? Respawned;

    /// <summary>Raised when a walking player uses a bed: the respawn point is set; the game may skip the night.</summary>
    public event Action? Slept;

    // Eye position of a player standing on the bed.
    private static Vector3 BedSpawn((int X, int Y, int Z) bed) => new(bed.X + 0.5f, bed.Y + 1 + PlayerBody.EyeHeight, bed.Z + 0.5f);

    public PlayerCharacter(Vector3 spawnPosition, InputManager inputManager, World world, Physics physics, BlockRules rules)
    {
        _world = world;
        _rules = rules;
        _physics = physics;
        Inventory = Inventory.ForPlayer(Registry.ItemRules);
        Inventory.Overflowed += stack => ToDrop.Enqueue((stack, false));
        StartPoint = spawnPosition;
        Camera = new Camera(spawnPosition);
        _currentChunkCoord = Camera.GetChunkCoord(Camera.Position);
        BindActions(inputManager);
    }

    /// <summary>Raises a chunk-change notification even when the player has not moved.</summary>
    public void ForceChunkUpdate()
    {
        _currentChunkCoord = Camera.GetChunkCoord(Camera.Position);
        OnChunkChanged?.Invoke(_currentChunkCoord);
    }

    public void Dispose()
    {
        if (_input != null) _input.MouseScrolled -= OnScroll;
    }

    private BlockRegistry Registry => _rules.Registry;

    /// <summary>Blocks collected by breaking while walking; placing while walking uses them up.</summary>
    public Inventory Inventory { get; }

    /// <summary>What falls to the ground next, because it had no room in the inventory or, when <c>Thrown</c>, because the player wants it to.</summary>
    public Queue<(ItemStack Stack, bool Thrown)> ToDrop { get; } = new();

    /// <summary>The selected bar slot, 0-based. Walking and flying each have their own bar and remember their own slot.</summary>
    public int SelectedSlot => IsWalking ? _carriedSlot : Hotbar.Selected;
    private int _carriedSlot;

    /// <summary>The block that the place action places: while walking what lies in the selected slot (0 for nothing), while flying any block.</summary>
    public ushort SelectedBlockId => IsWalking ? Inventory.Slots[_carriedSlot].Item : ChosenBlockId;

    /// <summary>The flying player's block. Defaults to the "starting_block" role (dirt), else the first block.</summary>
    private ushort ChosenBlockId => _selectedBlockId ??= Registry.GetRoleBlock(BlockRoles.StartingBlock) is var start and not 0
        ? start : (ushort)Math.Min(1, Registry.BlockCount - 1);

    /// <summary>Name of the block placed by the place action.</summary>
    public string SelectedBlockName => SelectedBlockId == 0 ? "-" : Registry.GetBlockName(SelectedBlockId) ?? "?";

    /// <summary>The nine number-key slots of the flying player, who has every block (walking uses the bar of <see cref="Inventory"/>); a block chosen with the wheel or middle click goes into the selected slot.</summary>
    public Hotbar Hotbar => _hotbar ??= StartingHotbar(Registry);
    private Hotbar? _hotbar;

    /// <summary>Hotbar labels of the default bar (the first nine blocks by ID, see StartingHotbar): key 1-9 and the block's display name.</summary>
    public static IReadOnlyList<(int Key, ushort BlockId, string Label)> HotbarSlots(BlockRegistry registry) =>
        Labels(StartingHotbar(registry).Slots, registry);

    // The first nine blocks by ID, without those whose file tags them to stay off a new bar (ores, crafted blocks).
    private static Hotbar StartingHotbar(BlockRegistry registry) => new(
        Enumerable.Range(1, Math.Max(0, registry.BlockCount - 1)).Select(id => (ushort)id)
            .Where(id => !registry.HasTag(id, Hotbar.NotOnStartingBarTag)));

    /// <summary>This player's hotbar labels: key 1-9 and the display name ("name" in its block file) of each slot; ID 0 and no name for an empty one.</summary>
    public IReadOnlyList<(int Key, ushort BlockId, string Label)> HotbarLabels =>
        Labels(IsWalking ? Inventory.Slots.Take(Inventory.HotbarSlots).Select(stack => stack.Item) : Hotbar.Slots, Registry);

    private static IReadOnlyList<(int Key, ushort BlockId, string Label)> Labels(IEnumerable<ushort> slots, BlockRegistry registry) =>
        [.. slots.Select((id, slot) => (slot + 1, id, id == 0 ? "" : registry.GetDisplayName(id)))];

    /// <summary>Selects hotbar slot n (0-based). Out-of-range slots are ignored, and empty ones while flying; walking, an empty slot is an empty hand.</summary>
    public void SelectSlot(int slot)
    {
        if (IsWalking)
        {
            if (slot is >= 0 and < Inventory.HotbarSlots) _carriedSlot = slot;
        }
        else if (Hotbar.SelectSlot(slot) is { } id) _selectedBlockId = id;
    }

    /// <summary>
    /// Takes a block into the hand. While flying it goes into the selected slot unless it is on the bar already. While
    /// walking the player must carry it: one from the grid changes places with what is in the selected slot.
    /// Returns whether it is in the hand now.
    /// </summary>
    public bool Choose(ushort id)
    {
        if (!IsWalking)
        {
            _selectedBlockId = id;
            Hotbar.Choose(id);
            return true;
        }
        if (id == SelectedBlockId) return true;
        int slot = Inventory.SlotOf(id);
        if (slot < 0) return false;
        if (slot < Inventory.HotbarSlots) _carriedSlot = slot;
        else return Inventory.Swap(slot, _carriedSlot);
        return true;
    }

    /// <summary>The blocks a flying player can choose from, in ID order: no open doors (closed ones that were used), no tools and no placeholder.</summary>
    public IReadOnlyList<ushort> Choices => _choices ??=
        [.. Enumerable.Range(1, Math.Max(0, Registry.BlockCount - 1)).Select(id => (ushort)id).Where(id => _rules.ItemOf(id) == id && Registry.CanStand(id) && id != Registry.GetRoleBlock(BlockRoles.Placeholder))];
    private IReadOnlyList<ushort>? _choices;

    /// <summary>Selects a block by name; unknown names and air are ignored.</summary>
    public void SelectBlock(string name)
    {
        if (Registry.TryGetBlockId(name, out ushort id) && id != 0 && Registry.CanStand(id)) Choose(id);
    }

    /// <summary>Captures position, view direction, mode and selected block for saving.</summary>
    public PlayerSave CaptureSave()
    {
        // The body's true eye, not the camera, which may still trail a step up.
        var eye = Body?.EyePosition ?? Camera.Position;
        return new(eye.X, eye.Y, eye.Z, Camera.Yaw, Camera.Pitch, IsWalking, Registry.GetBlockName(ChosenBlockId), Health: Health.Health,
            Stacks: Inventory.ToStacks(Registry.GetBlockName), Slot: _carriedSlot, Hotbar: Hotbar.ToNames(Registry.GetBlockName),
            Bed: Bed is { } bed ? [bed.X, bed.Y, bed.Z] : null, ToolWear: ToolWear.ToNames(Registry), Food: Health.Food);
    }

    /// <summary>What a server keeps for this player: inventory, health, bed and worn tools.</summary>
    public Networking.Belongings CaptureBelongings()
    {
        return new(Networking.WireStack.Of(Inventory), (byte)_carriedSlot, Health.Health, Bed,
            [.. ToolWear.Used.Select(u => new Networking.WireWear(u.Item, (ushort)Math.Min(u.Uses, ushort.MaxValue)))], MathF.Ceiling(Health.Food));
    }

    /// <summary>Takes over what a server kept, instead of what this game had.</summary>
    public void RestoreBelongings(Networking.Belongings kept)
    {
        Inventory.LoadStacks(kept.Stacks.Where(s => Registry.GetBlockName(s.Item) != null).Select(s => new SavedStack(s.Slot, Registry.GetBlockName(s.Item)!, s.Count)), IdOf);
        _carriedSlot = Math.Min((int)kept.Slot, Inventory.HotbarSlots - 1);
        Health.Restore(kept.Health, kept.Food);
        _bedUnchecked = false;
        Bed = kept.Bed;
        ToolWear.LoadNames(kept.Wear.Where(w => Registry.GetBlockName(w.Item) != null).ToDictionary(w => Registry.GetBlockName(w.Item)!, w => (int)w.Uses), Registry);
    }

    /// <summary>Turns the view to a direction in degrees.</summary>
    public void Look(float yaw, float pitch) => Camera.Rotate(yaw - Camera.Yaw, Camera.Pitch - pitch);

    /// <summary>Restores a saved state: position, view direction, walking mode and selected block.</summary>
    public void Restore(PlayerSave save)
    {
        SetPosition(new Vector3(save.X, save.Y, save.Z));
        Look(save.Yaw, save.Pitch);
        if (IsWalking) ToggleWalkMode();
        Hotbar.LoadNames(save.Hotbar, IdOf);
        if (save.SelectedBlock != null) SelectBlock(save.SelectedBlock);
        if (save.Walking) ToggleWalkMode();
        Health.Restore(save.Health, save.Food);
        Inventory.LoadStacks(save.Stacks ?? [], IdOf);
        ToolWear.LoadNames(save.ToolWear, Registry);
        _carriedSlot = Math.Clamp(save.Slot ?? 0, 0, Inventory.HotbarSlots - 1);
        Bed = save.Bed is [int bx, int by, int bz] ? (bx, by, bz) : null;
    }

    private ushort? IdOf(string name) => Registry.TryGetBlockId(name, out ushort id) ? id : null;

    /// <summary>Goes along the bar while walking, and through all placeable blocks while flying.</summary>
    public void CycleBlock(int steps)
    {
        if (IsWalking)
        {
            _carriedSlot = ((_carriedSlot + steps) % Inventory.HotbarSlots + Inventory.HotbarSlots) % Inventory.HotbarSlots;
            return;
        }
        int placeable = Registry.BlockCount - 1;
        if (placeable <= 0) return;
        int index = ((SelectedBlockId - 1 + steps) % placeable + placeable) % placeable;
        // Not a choice of its own: an open door is a closed one that was used, and tools work without being held.
        for (int skipped = 0; skipped < placeable && (_rules.ItemOf((ushort)(index + 1)) != index + 1 || !Registry.CanStand((ushort)(index + 1))); skipped++)
            index = ((index + Math.Sign(steps)) % placeable + placeable) % placeable;
        Choose((ushort)(index + 1));
    }

    private void OnScroll(float amount) { if (InteractionEnabled) CycleBlock(amount > 0 ? -1 : 1); }

    /// <summary>Two Space presses within this many seconds switch between flying and walking.</summary>
    public const double DoubleTapSeconds = 0.3;
    /// <summary>Seconds clock for double-tap detection; tests replace it.</summary>
    public Func<double> Clock { get; set; } = () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
    private double? _lastJumpPress;

    private void OnJumpPressed()
    {
        if (!InteractionEnabled) return;
        double now = Clock();
        if (_lastJumpPress is { } last && now - last <= DoubleTapSeconds)
        {
            SwitchMode();
            _lastJumpPress = null; // A third press starts a new double tap.
            return;
        }
        _lastJumpPress = now;
    }

    /// <summary>
    /// Whether the player may fly. Without it they always walk, and wherever they are put without a body they wait until
    /// <see cref="Land"/> finds the ground.
    /// </summary>
    public bool CanFly { get; set; } = true;

    private void SwitchMode()
    {
        if (CanFly) ToggleWalkMode();
    }

    /// <summary>Puts a player who may not fly onto the ground, once the chunks around are there.</summary>
    public void Land()
    {
        var at = Camera.Position - new Vector3(0, PlayerBody.EyeHeight, 0);
        if (!Landing.TryFind((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y), (int)MathF.Floor(at.Z), (int)LowestY, CellAt, out var place)) return;
        if (place is not { } feet)
        {
            // A world graph without any ground: only flying helps.
            CanFly = true;
            return;
        }
        SetPosition(new Vector3(feet.X + 0.5f, feet.Y + PlayerBody.EyeHeight, feet.Z + 0.5f));
        ToggleWalkMode();
    }

    private LandingCell CellAt(int x, int y, int z)
    {
        if (_world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z)) is null) return LandingCell.Unloaded;
        if (Registry.GetContactDamage(GetBlock(x, y, z)) > 0) return LandingCell.Danger;
        return _world.IsFluid(x, y, z) ? LandingCell.Water : _world.IsSolidForMovement(x, y, z) ? LandingCell.Ground : LandingCell.Free;
    }

    /// <summary>Switches between free flight and walking with gravity and collision.</summary>
    public void ToggleWalkMode()
    {
        if (Body != null) { Body = null; return; }
        Health.ResetFall();
        Body = new PlayerBody(Camera.Position - new Vector3(0, PlayerBody.EyeHeight, 0), _world.IsSolidForMovement, _world.IsFluid, shapeAt: _world.ShapeAt, current: _world.Current);
    }

    /// <summary>A walking player whose feet fall below this height has left the world (for example
    /// over a node tree with no ground) and is put back up, flying.</summary>
    public const float VoidY = EdwinCraft.Core.Terrain.Generation.TerrainGenerator.SeaLevel - 256;
    // On a planet nobody falls out: the mantle is rock.
    private float LowestY => _rules.LowestY == int.MinValue ? VoidY : _rules.LowestY - 16;
    /// <summary>Height the player is put back to after falling into the void.</summary>
    public const float RescueY = 100;

    private const float PushDecay = 3.5f;
    private Vector2 _push, _pressure;

    /// <summary>Knocks a walking player away; the speed fades within about a second.</summary>
    public void Push(Vector2 velocity) => _push = velocity;

    /// <summary>Moves a walking player with something that is in their way, during the next step only.</summary>
    public void Press(Vector2 velocity) => _pressure = velocity;

    /// <summary>Advances the walking body and moves the camera to its eyes.</summary>
    public void Walk(float seconds, Vector2 horizontalVelocity, bool jump, bool sneak = false)
    {
        if (!CheckBed() || Body is not { } body) return;
        body.Step(seconds, horizontalVelocity + _push + _pressure, jump, sneak);
        _push *= MathF.Exp(-PushDecay * seconds);
        _pressure = default;
        if (body.Position.Y < LowestY)
        {
            // Flying, so the player is not stuck falling again or inside terrain at the rescue height.
            Body = null;
            SetPosition(new Vector3(Camera.Position.X, RescueY, Camera.Position.Z));
            return;
        }
        SetPosition(body.SmoothedEyePosition);
        UpdateHealth(seconds, body);
    }

    /// <summary>
    /// Takes over where a server's simulation has the player, instead of <see cref="Walk"/>: the walking body follows,
    /// so building, footsteps, saving and health work as in a local game.
    /// </summary>
    /// <param name="shownFeet">Where the feet are drawn, between two ticks of the simulation.</param>
    /// <param name="moved">The server put the player somewhere else, which is not a fall.</param>
    public void Follow(in PlayerSimState state, Vector3 shownFeet, float seconds, bool moved)
    {
        if (moved) Health.ResetFall();
        if (Body is { } body)
        {
            body.Restore(state.Feet, state.VerticalVelocity, state.OnGround);
            // Right after a mode switch the server may still have the player flying.
            if (state.Walking) UpdateHealth(seconds, body);
        }
        SetPosition(shownFeet + new Vector3(0, PlayerBody.EyeHeight, 0));
    }

    private void UpdateHealth(float seconds, PlayerBody body)
    {
        var eye = body.EyePosition;
        Health.Update(seconds, body.Position.Y, body.OnGround, body.InFluid,
            _world.IsFluid((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z)),
            ContactDamage(body.Position, eye));
        if (!Health.IsDead) return;
        if (Died is not { } died) Respawn();
        else if (!_waitsForRespawn)
        {
            _waitsForRespawn = true;
            died();
        }
    }

    /// <summary>
    /// Called once when the player dies. While it is set, they stay dead until <see cref="Respawn"/> is called; without
    /// it they respawn at once.
    /// </summary>
    public Action? Died { get; set; }
    private bool _waitsForRespawn;

    /// <summary>
    /// Puts a dead player back with full health. With a bed that still stands, on top of it and walking; otherwise at
    /// the start position, flying like after a teleport: it may be high in the air or in chunks that are not loaded yet.
    /// A bed that is too far away to look at is checked once its chunk is loaded.
    /// </summary>
    public void Respawn()
    {
        _waitsForRespawn = false;
        if (RespawnOnServer is { } ask)
        {
            Health.Reset();
            ask(Bed);
            Respawned?.Invoke();
            return;
        }
        if (Bed != null && BedStands() == false) Bed = null;
        Teleport(SpawnPoint);
        _bedUnchecked = Bed != null && BedStands() == null;
        if (Bed != null) ToggleWalkMode();
        Health.Reset();
        Respawned?.Invoke();
    }

    /// <summary>While playing on a server: asks it to bring the dead player back, at the given bed if there is one.</summary>
    public Action<(int X, int Y, int Z)?>? RespawnOnServer { get; set; }

    /// <summary>Whether a dead player comes back at their bed, as far as that is known.</summary>
    public bool WakesAtBed => Bed != null && BedStands() != false;

    private bool _bedUnchecked;

    /// <summary>Whether the block of <see cref="Bed"/> still is a bed; null while its chunk is not loaded.</summary>
    private bool? BedStands()
    {
        if (Bed is not { } bed || BedId == 0) return false;
        if (_world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(bed.X, bed.Y, bed.Z)) is null) return null;
        return GetBlock(bed.X, bed.Y, bed.Z) == BedId;
    }

    /// <summary>After a respawn in unloaded chunks: false when the bed turned out to be gone and the player went on to the start position.</summary>
    private bool CheckBed()
    {
        if (!_bedUnchecked || BedStands() is not { } stands) return true;
        _bedUnchecked = false;
        if (stands) return true;
        Bed = null;
        Teleport(StartPoint);
        return false;
    }

    // The worst contactDamage (lava) among the cells at the feet, the middle and the eyes of the body.
    private float ContactDamage(Vector3 feet, Vector3 eye)
    {
        var registry = Registry;
        int x = (int)MathF.Floor(feet.X), z = (int)MathF.Floor(feet.Z);
        float damage = 0;
        for (int y = (int)MathF.Floor(feet.Y); y <= (int)MathF.Floor(eye.Y); y++)
            damage = MathF.Max(damage, registry.GetContactDamage(GetBlock(x, y, z)));
        return damage;
    }

    // Blocks with something in them, which a walking player opens.
    private bool Opens(ushort block) => block != 0 && (block == Registry.GetRoleBlock(BlockRoles.Chest)
        || block == Registry.GetRoleBlock(BlockRoles.Furnace) || block == Registry.GetRoleBlock(BlockRoles.FurnaceLit));

    /// <summary>Raised when a walking player uses the chest or furnace at a block.</summary>
    public event Action<int, int, int>? ChestUsed;

    /// <summary>Blocks at which a walking player crafts (<see cref="Recipe.Station"/>).</summary>
    public IReadOnlySet<ushort> CraftingStations { get; set; } = new HashSet<ushort>();

    /// <summary>Raised when a walking player uses one of the <see cref="CraftingStations"/>.</summary>
    public event Action? StationUsed;

    private ushort BedId => Registry.GetRoleBlock(BlockRoles.Bed);

    /// <summary>Sleeps in the bed at a block: it becomes the respawn point (see <see cref="Slept"/>).</summary>
    public void SleepIn(int x, int y, int z)
    {
        _bedUnchecked = false;
        Bed = (x, y, z);
        Slept?.Invoke();
    }

    /// <summary>Moves relative to the horizontal look direction and raises chunk-change events when needed.</summary>
    /// <summary>Moves the flying player by a world-space offset (see <see cref="PlayerMotion.FlightOffset"/>).</summary>
    public void Move(Vector3 offset) => SetPosition(Camera.Position + offset);

    /// <summary>Jumps to a position, flying, so the player does not fall through chunks that are not loaded yet.</summary>
    public void Teleport(Vector3 position)
    {
        Body = null;
        (_push, _pressure) = (default, default);
        Health.ResetFall();
        SetPosition(position);
    }

    /// <summary>
    /// Raised with the offset (a multiple of the world period along X and/or Z) when the player
    /// crossed the border of a wrap-around world and was moved to the opposite side.
    /// </summary>
    public event Action<Vector3>? Wrapped;

    /// <summary>
    /// Places the camera at a world position and raises chunk-change events when needed. On a
    /// wrap-around world the position is made canonical first: crossing the border moves the player
    /// (and the walking body) to the same spot on the opposite side, which looks identical.
    /// </summary>
    public void SetPosition(Vector3 position)
    {
        Vector3 canonical = WorldWrap.Position(position);
        if (canonical != position)
        {
            Vector3 offset = canonical - position;
            if (Body is { } body) body.Position += offset;
            position = canonical;
            Wrapped?.Invoke(offset);
        }
        Camera.Position = position;
        ChunkCoord newChunk = Camera.GetChunkCoord(Camera.Position);
        if (newChunk != _currentChunkCoord)
        {
            _currentChunkCoord = newChunk;
            OnChunkChanged?.Invoke(_currentChunkCoord);
        }
    }

    private void BindActions(InputManager inputManager)
    {
        inputManager.SetActionBindings(Actions.DestroyBlock, DestroyBlock);
        inputManager.SetActionBindings(Actions.PlaceBlock, PlaceBlock);
        inputManager.SetActionBindings(Actions.PickBlock, () => PickBlock());
        inputManager.SetActionBindings(Actions.ToggleWalkMode, SwitchMode);
        inputManager.SetActionBindings(Actions.Up, OnJumpPressed);
        for (int slot = 0; slot < 9; slot++)
        {
            int captured = slot;
            inputManager.SetActionBindings(Actions.HotbarSlot1 + slot, () => SelectSlot(captured));
        }
        _input = inputManager;
        inputManager.MouseScrolled += OnScroll;
    }

    /// <summary>When false (game paused), clicks neither break, place nor pick blocks.</summary>
    public bool InteractionEnabled { get; set; } = true;

    /// <summary>Raised with the block position and ID just before a block is broken.</summary>
    public event Action<Vector3, ushort>? BlockBroken;
    /// <summary>Raised after a block was placed: its position and id.</summary>
    public event Action<Vector3, ushort>? BlockPlaced;

    /// <summary>Raises <see cref="BlockBroken"/> for something that breaks like a block (a cut branch), so it gets the block's debris and sound.</summary>
    public void RaiseBlockBroken(Vector3 position, ushort block) => BlockBroken?.Invoke(position, block);

    /// <summary>Trees, characters and other things the break button can act on besides blocks.</summary>
    public List<IAimTarget> AimTargets { get; } = [];

    /// <summary>Mining progress on the aimed <see cref="AimHit"/> (by key) while walking; 0..1.</summary>
    public float TargetProgress { get; private set; }
    private long? _targetKey;
    private double _targetCooldown;

    /// <summary>The nearest non-block target under the crosshair when it is nearer than the aimed block, else null.</summary>
    public AimHit? AimedTarget()
    {
        if (AimTargets.Count == 0) return null;
        var eye = Camera.Position;
        var dir = Vector3.Normalize(Camera.Front);
        BlockResult block = AimRay();
        float limit = block.Hit ? BlockEntryDistance(eye, dir, block.HitPosition.X, block.HitPosition.Y, block.HitPosition.Z) : Reach;
        AimHit? best = null;
        foreach (var target in AimTargets)
            if (target.Aim(eye, dir, best?.Distance ?? limit) is { } hit && hit.Distance <= (best?.Distance ?? limit)) best = hit;
        return best;
    }

    /// <summary>Distance along a ray to where it enters a block cell (slab test).</summary>
    public static float BlockEntryDistance(Vector3 origin, Vector3 dir, int x, int y, int z)
    {
        float tMin = 0, tMax = float.MaxValue;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
            float d = axis == 0 ? dir.X : axis == 1 ? dir.Y : dir.Z;
            float lo = axis == 0 ? x : axis == 1 ? y : z;
            if (MathF.Abs(d) < 1e-8f) continue;
            float t1 = (lo - o) / d, t2 = (lo + 1 - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
        }
        return tMin;
    }

    /// <summary>Seconds between swings (<see cref="AimHit.Strike"/>) while a walking player mines a target.</summary>
    public const double StrikeSeconds = 0.5;
    private double _strikeTimer;

    /// <summary>Seconds between repeated creative tree cuts while the button stays held.</summary>
    public const double TargetRepeatSeconds = 0.3;

    // Acts on a non-block target. Punches (BreakSeconds 0) and flying cuts act at once and then wait their cooldown
    // while the button stays held; a walking player mines a branch by holding the button for BreakSeconds.
    // Returns whether a target was aimed (then blocks are left alone).
    private bool UpdateTarget(double seconds, bool held, bool clicked)
    {
        if (AimedTarget() is not { } hit) { _targetKey = null; TargetProgress = 0; return false; }
        if (hit.Key != _targetKey) { _targetKey = hit.Key; TargetProgress = 0; }
        Mining.Cancel();
        ToolInUse = IsWalking && held ? hit.Tool : null;
        if (hit.BreakSeconds <= 0 || !IsWalking)
        {
            if (_targetCooldown > 0) return true;
            _targetCooldown = hit.BreakSeconds <= 0 ? hit.Cooldown : TargetRepeatSeconds;
            hit.Act(IsWalking);
            if (IsWalking) WearDown(hit.Tool);
            return true;
        }
        if (!held) return true;
        if (TargetProgress == 0) _strikeTimer = 0;
        _strikeTimer -= seconds;
        if (_strikeTimer <= 0)
        {
            _strikeTimer += StrikeSeconds;
            if (_strikeTimer <= 0) _strikeTimer = StrikeSeconds;
            hit.Strike?.Invoke();
        }
        TargetProgress += (float)(seconds / hit.BreakSeconds);
        if (TargetProgress >= 1)
        {
            TargetProgress = 0;
            _targetKey = null;
            hit.Act(true);
            WearDown(hit.Tool);
        }
        return true;
    }

    /// <summary>Seconds a break/place button must be held before it starts repeating.</summary>
    public const double RepeatDelay = 0.3;
    /// <summary>Seconds between repeated breaks/places while the button stays held.</summary>
    public const double RepeatInterval = 0.2;
    private readonly HeldAction _heldDestroy = new(), _heldPlace = new();

    private sealed class HeldAction
    {
        private double _held, _next = RepeatDelay;
        public void Update(bool pressed, double seconds, Action action)
        {
            if (!pressed) { _held = 0; _next = RepeatDelay; return; }
            _held += seconds;
            if (_held < _next) return;
            action();
            // At most one repeat per update, so a long frame doesn't dig a tunnel.
            _next = Math.Max(_next + RepeatInterval, _held);
        }
    }

    /// <summary>Repeats breaking or placing while the mouse button stays held (the click itself acts once).</summary>
    public void UpdateHeldActions(double seconds)
    {
        if (_input == null) return;
        bool destroyHeld = _input.IsActionPressed(Actions.DestroyBlock);
        _targetCooldown = Math.Max(0, _targetCooldown - seconds);
        if (!destroyHeld) { _targetKey = null; TargetProgress = 0; }
        if (InteractionEnabled && destroyHeld && UpdateTarget(seconds, true, false)) { _heldPlace.Update(_input.IsActionPressed(Actions.PlaceBlock), seconds, RepeatPlace); return; }
        if (IsWalking) UpdateMining(seconds, destroyHeld);
        else
        {
            Mining.Cancel();
            ToolInUse = null;
            _heldDestroy.Update(destroyHeld, seconds, DestroyBlock);
        }
        _heldPlace.Update(_input.IsActionPressed(Actions.PlaceBlock), seconds, RepeatPlace);
    }

    /// <summary>Reach of block interaction, in blocks.</summary>
    public const float Reach = 5.0f;

    /// <summary>Casts the interaction ray from the player camera.</summary>
    /// <param name="fluids">Whether it ends at a fluid too.</param>
    public BlockResult AimRay(bool fluids = false) =>
        _physics.CastRay(MathHelper.ToGeneric(Camera.Position), MathHelper.ToGeneric(Camera.Front), Reach, fluids);

    /// <summary>Selects the block under the crosshair for placing (middle click); a walking player must carry it. Returns whether one was picked.</summary>
    public bool PickBlock()
    {
        if (!InteractionEnabled) return false;
        BlockResult hit = AimRay();
        if (!hit.Hit) return false;
        ushort id = _world.GetBlockAt(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z);
        if (id == 0 || id == Registry.GetRoleBlock(BlockRoles.Placeholder)) return false;
        return Choose(_rules.ItemOf(id));
    }

    /// <summary>Breaking takes time while walking (by block hardness); flying breaks instantly.</summary>
    public BlockMining Mining { get; } = new();

    /// <summary>How worn the carried tools are.</summary>
    public ToolWear ToolWear { get; } = new();

    /// <summary>Raised when a tool is worn out and gone.</summary>
    public event Action<Tool>? ToolBroke;

    /// <summary>Raised once when a walking player starts on a block that is too hard for the tools they wear.</summary>
    public event Action<ushort>? TooHard;
    private (int X, int Y, int Z)? _tooHard;

    private void WearDown(Tool? tool)
    {
        if (tool != null && ToolWear.Use(tool, Inventory)) ToolBroke?.Invoke(tool);
    }

    /// <summary>The tool the walking player is working with right now; null for bare hands or while doing nothing.</summary>
    public Tool? ToolInUse { get; private set; }

    /// <summary>Mines the aimed block while the break button is held; breaks it when the progress is full.</summary>
    public void UpdateMining(double seconds, bool held)
    {
        if (!InteractionEnabled) { Mining.Cancel(); ToolInUse = null; return; }
        BlockResult hit = held ? AimRay() : default;
        (int, int, int)? target = hit.Hit && _rules.CanBreak(hit.HitPosition.Y) ? (hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z) : null;
        ushort block = hit.Hit ? GetBlock(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z) : (ushort)0;
        ToolInUse = block == 0 ? null : Toolbox.For(block, Inventory, Registry);
        if (target != null && !Toolbox.Breaks(ToolInUse, block, Registry))
        {
            if (_tooHard != target) TooHard?.Invoke(block);
            _tooHard = target;
            target = null;
        }
        else _tooHard = null;
        if (Mining.Update((float)seconds, target, Registry.GetHardness(block), held, ToolInUse?.Speed ?? 1))
        {
            BreakBlock(hit);
            WearDown(ToolInUse);
        }
    }

    private void DestroyBlock()
    {
        if (!InteractionEnabled) return;
        // Punches and creative tree cuts act on the click itself.
        if (UpdateTarget(0, false, true)) return;
        // Walking players mine over time (UpdateMining); the click itself only starts it.
        if (IsWalking) return;
        BreakBlock(AimRay());
    }

    private void BreakBlock(BlockResult hit)
    {
        if (!hit.Hit) return;
        var (x, y, z) = (hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z);
        ushort block = GetBlock(x, y, z);
        if (block == 0 || !_rules.CanBreak(y)) return;
        BlockBroken?.Invoke(new Vector3(x, y, z), block);
        var gained = IsWalking ? _rules.Yield(x, y, z) : [];
        _rules.Break(x, y, z);
        foreach (var (item, count) in gained) Inventory.Add(item, count);
    }

    /// <summary>Raised after the player opened or closed a door, with its lowest block and whether it is open now.</summary>
    public event Action<Vector3, bool>? DoorUsed;

    private void PlaceBlock() => PlaceBlock(repeated: false);
    private void RepeatPlace() => PlaceBlock(repeated: true);

    /// <summary>Raised after the player ate the block with this id.</summary>
    public event Action<ushort>? Ate;

    /// <summary>
    /// A hurt walking player (or a hungry one, with hunger on) eats the food in the hand instead of placing it, one piece per click. Returns whether the
    /// click is used up.
    /// </summary>
    private bool Eat(bool repeated)
    {
        ushort block = SelectedBlockId;
        if (!IsWalking || Registry.GetFood(block) is not (> 0 and var food)) return false;
        // The last bite may be enough; holding on would then put the next piece on the ground.
        if (repeated) return true;
        if (!Health.CanEat || !Inventory.TryTake(block, preferred: _carriedSlot)) return false;
        Health.Eat(food);
        Ate?.Invoke(block);
        return true;
    }

    /// <summary>Raised after the player filled or emptied a bucket, with the block of fluid.</summary>
    public event Action<Vector3>? BucketUsed;

    /// <summary>A bucket in a walking player's hand is filled or poured out, once per click. Returns whether the click is used up.</summary>
    private bool UseBucket(in BlockResult hit, bool repeated)
    {
        if (!IsWalking || !Registry.IsBucket(SelectedBlockId)) return false;
        if (repeated || AimedTarget() != null) return true;
        if (Buckets.Use(Inventory, _carriedSlot, AimRay(fluids: true), hit) is var (x, y, z)) BucketUsed?.Invoke(new Vector3(x, y, z));
        return true;
    }

    /// <summary>
    /// Asked first when the place button is pressed or held (then true) with a block in the hand: whoever returns true
    /// has done something else with it, like throwing a fishing line.
    /// </summary>
    public event Func<ushort, bool, bool>? UseHeld;

    private bool UsesHeld(bool repeated)
    {
        if (UseHeld == null || SelectedBlockId is not (not 0 and var held)) return false;
        foreach (var use in UseHeld.GetInvocationList().Cast<Func<ushort, bool, bool>>())
            if (use(held, repeated)) return true;
        return false;
    }

    private bool _placeUsedUp;

    private bool Use(Action<bool> use)
    {
        use(IsWalking);
        return true;
    }

    private void PlaceBlock(bool repeated)
    {
        if (!InteractionEnabled) return;
        // Holding on after picking a fruit must not build with what is in the hand.
        if (repeated && _placeUsedUp) return;
        _placeUsedUp = !repeated && AimedTarget() is { Use: { } use } && Use(use);
        if (_placeUsedUp || UsesHeld(repeated)) return;
        BlockResult hit = AimRay();

        if (hit.Hit)
        {
            // A walking player uses a bed instead of building on it; flying (creative) builds as usual.
            if (IsWalking && BedId != 0 && GetBlock(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z) == BedId)
            {
                SleepIn(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z);
                return;
            }
            if (IsWalking && Opens(GetBlock(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z)))
            {
                if (!repeated && AimedTarget() == null) ChestUsed?.Invoke(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z);
                return;
            }
            if (IsWalking && CraftingStations.Contains(GetBlock(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z)))
            {
                if (!repeated && AimedTarget() == null) StationUsed?.Invoke();
                return;
            }
            if (_rules.DoorAt(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z) is { } door)
            {
                // Holding the button does not flap it, and nobody shuts themselves into a leaf.
                if (repeated || AimedTarget() != null) return;
                if (door.Open && (Body?.Overlaps(door.X, door.Y, door.Z) == true || Body?.Overlaps(door.X, door.Y + 1, door.Z) == true)) return;
                _rules.UseDoor(door.X, door.Y, door.Z);
                DoorUsed?.Invoke(new Vector3(door.X, door.Y, door.Z), !door.Open);
                return;
            }
            if (UseBucket(hit, repeated) || !_rules.StartsOn(hit, SelectedBlockId) && Eat(repeated)) return;
            if (SelectedBlockId == 0) return;
            if (_rules.PlacementAt(hit, SelectedBlockId, Camera.Front) is not var (placeX, placeY, placeZ, block)) return;
            // Walking players cannot place a block inside themselves, and nobody into a tree trunk.
            if (Body?.Overlaps(placeX, placeY, placeZ, Registry.ShapeOf(block)) == true) return;
            if (_world.ExtraSolid?.Invoke(placeX, placeY, placeZ) == true) return;
            if (!_rules.Fits(placeX, placeY, placeZ, block)) return;
            // A tree or character in front of the block hides it: nothing to build on there.
            if (AimedTarget() != null) return;
            // Walking players build from what they collected; flying is unlimited.
            if (IsWalking && !Inventory.TryTake(SelectedBlockId, preferred: _carriedSlot)) return;

            _rules.Place(placeX, placeY, placeZ, block);
            BlockPlaced?.Invoke(new Vector3(placeX, placeY, placeZ), block);
        }
        else if (!UseBucket(hit, repeated)) Eat(repeated);
    }

    private ushort GetBlock(int x, int y, int z) => _world.GetBlockAt(x, y, z);
}
