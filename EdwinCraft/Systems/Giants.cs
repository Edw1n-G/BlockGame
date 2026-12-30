using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Giants;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Vegetation;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.UI.Hud;
using EdwinCraft.Player;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Systems;

/// <summary>
/// Giants in the running world (<see cref="GiantWorld"/> moves them): they are called with their idol, walk and fight, break
/// blocks and fell trees, push and hurt whoever is in the way, and can be hit limb by limb. A server does not know them, so
/// there are none on one.
/// </summary>
public sealed class Giants : IGameFeature, IAimTarget
{
    public static int Order => 145;

    public static IGameSystem? Create(GameWorld game) =>
        game.Multiplayer == null && GiantKind.LoadContent() is { Count: > 0 } kinds ? new Giants(game, kinds) : null;

    /// <summary>How far in front of the player a giant appears.</summary>
    private const float SummonDistance = 13;
    /// <summary>What a player in creative mode does with one hit.</summary>
    private const float FlyingHarm = 8;
    /// <summary>Share of a tool's speed that counts as harm: on the parts it is made for, and on others.</summary>
    private const float RightTool = 0.6f, WrongTool = 0.15f;
    private const float TreeSeconds = 0.2f;
    /// <summary>Broken blocks that throw up pieces each tick; the rest vanish in the dust of these.</summary>
    private const int MostDebris = 8;
    /// <summary>How far one hears and sees a step.</summary>
    private const float StepRange = 60;

    private readonly GameWorld _game;
    private readonly GiantWorld _giants;
    private readonly Dictionary<ushort, GiantKind> _idols = [];
    private readonly Dictionary<Giant, Matrix4x4[]> _poses = [];
    private readonly string? _file;
    private float _sinceTrees;
    private int _debris;

    private Giants(GameWorld game, IReadOnlyDictionary<string, GiantKind> kinds)
    {
        _game = game;
        var ground = new Ground(game, () => game.Settings.GiantsBreakBlocks);
        ground.Broken += OnBroken;
        _giants = new GiantWorld(kinds, ground, new Random());
        foreach (var kind in kinds.Values)
            if (kind.Summon is { } idol && game.Registry.TryGetBlockId(idol, out ushort id)) _idols[id] = kind;
        if (game.SaveFolder is { } folder)
        {
            _file = Path.Combine(folder, GiantWorld.FileName);
            try { _giants.Load(_file); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // Saving would replace a file that someone may still be able to repair.
                Console.Error.WriteLine($"[Giants] Could not load {_file}: {e.Message}. Giants are not saved in this session.");
                _file = null;
            }
        }
        _giants.Stepped += OnStep;
        _giants.Impacted += OnImpact;
        _giants.LegBroke += (giant, leg) =>
        {
            Sound(leg.Foot, giant.Kind.Sounds.Impact);
            Dust(leg.Foot, 14, 2);
        };
        _giants.Died += giant => Sound(giant.Place, giant.Kind.Sounds.Die);
        _giants.Vanished += LeaveLoot;
        game.Player.AimTargets.Add(this);
        game.Player.UseHeld += Use;
        game.Characters.MoreDraws.Add(FillDraws);
        game.AddToDisplay(new GiantBar(Nearest));
    }

    private Vector3 Feet => _game.Player.Camera.Position - new Vector3(0, PlayerBody.EyeHeight, 0);

    // ---- calling one ----

    private bool Use(ushort held, bool repeated)
    {
        if (!_idols.TryGetValue(held, out var kind)) return false;
        if (repeated) return true;
        var front = _game.Player.Camera.Front;
        var ahead = new Vector3(front.X, 0, front.Z);
        ahead = ahead.LengthSquared() > 1e-4f ? Vector3.Normalize(ahead) : Vector3.UnitZ;
        // It looks at whoever called it.
        var giant = _giants.Summon(kind, WorldWrap.Position(Feet + ahead * SummonDistance), MathF.Atan2(-ahead.X, -ahead.Z));
        if (giant == null)
        {
            _game.Host.ShowNotice(T("giant.no_room"));
            return true;
        }
        if (_game.Player.IsWalking) _game.Player.Inventory.TryTake(held, preferred: _game.Player.SelectedSlot);
        Sound(giant.Place, kind.Sounds.Appear);
        foreach (var leg in giant.Legs) Dust(leg.Foot, 20, 3);
        _game.Host.ShowNotice(T("giant.appears", NameOf(kind)));
        return true;
    }

    private static string NameOf(GiantKind kind) => T($"giant.{kind.Name}");

    // ---- the simulation ----

    public void Tick(double seconds)
    {
        // Their feet would follow terrain that is only tried out.
        if (_game.ShowsLiveTree) return;
        _debris = 0;
        var player = _game.Player;
        bool prey = player.IsWalking && !player.Health.IsDead && _game.Settings.Difficulty != Difficulty.Peaceful;
        _giants.Tick((float)seconds, Feet, prey);
        if ((_sinceTrees += (float)seconds) < TreeSeconds) return;
        _sinceTrees = 0;
        foreach (var giant in _giants.All) FellTrees(giant);
        foreach (var gone in _poses.Keys.Except(_giants.All).ToList()) _poses.Remove(gone);
    }

    public void Update(float seconds)
    {
        // A body in the way pushes; one can stand beside a foot, but not in it.
        if (_game.Player.Body == null || _giants.All.Count == 0) return;
        var way = _giants.Overlap(Feet, PlayerBody.Height, PlayerBody.HalfWidth);
        if (way != default) _game.Player.Press(Vector2.Normalize(way) * MathF.Min(way.Length() * 10, 7));
    }

    // Trunks that are in the way of its body or legs.
    private void FellTrees(Giant giant)
    {
        if (!_game.Settings.GiantsBreakBlocks || _game.Find<Trees>() is not { } trees) return;
        var shapes = giant.Shapes().Select(shape => shape.Shape).ToList();
        FellTrees(trees, giant.Place, giant.Kind.Reach, giant.Place, (from, to, radius) => shapes.Any(shape =>
        {
            var (here, there) = shape.Nearest(from, to);
            return Vector3.Distance(here, there) < shape.Radius + radius;
        }));
    }

    private static void FellTrees(Trees trees, Vector3 place, float reach, Vector3 from, Func<Vector3, Vector3, float, bool> hit)
    {
        var (x, y, z) = ((int)MathF.Floor(place.X), (int)MathF.Floor(place.Y), (int)MathF.Floor(place.Z));
        // Felling changes the list that is gone through.
        foreach (var tree in trees.Forest.Nearby(x, y, z, (int)MathF.Ceiling(reach), slope: 8).ToList())
        {
            var foot = WorldWrap.NearestImage(tree.Base, place);
            var (height, _) = tree.RoughBounds();
            if (hit(foot, foot + new Vector3(0, height * 0.6f, 0), 0.3f)) trees.Topple(tree, from);
        }
    }

    private void OnStep(Giant giant, Vector3 foot)
    {
        if (Vector3.Distance(WorldWrap.NearestImage(foot, Feet), Feet) > StepRange) return;
        Sound(foot, giant.Kind.Sounds.Step);
        Dust(foot, giant.Kind.Legs.Count > 3 ? 3 : 10, 1.2f);
    }

    private void OnImpact(GiantImpact impact)
    {
        Sound(impact.Place, impact.Giant.Kind.Sounds.Impact);
        Dust(impact.Place, 40, 1.5f + impact.Radius);
        if (_game.Settings.GiantsBreakBlocks && impact.Strength > 0 && _game.Find<Trees>() is { } trees)
            FellTrees(trees, impact.Place, impact.Radius, impact.Place, (from, _, _) => Vector3.Distance(from, impact.Place) < impact.Radius);
        if (impact.Damage <= 0) return;

        var player = _game.Player;
        if (player.Body is { } body && !player.Health.IsDead && Force(impact, Feet) is > 0 and var force)
        {
            player.Health.TakeDamage(impact.Damage * force, DamageCause.Hit);
            // On Peaceful nobody is hurt, and it would not have aimed at them either.
            var away = Away(WorldWrap.NearestImage(impact.Place, Feet), Feet);
            player.Push(away * (4 + 8 * force));
            body.Launch(4 + 5 * force);
        }
        foreach (var npc in _game.Characters.Entities.All)
            if (!npc.KnockedOut && Force(impact, npc.Body.Position) is > 0 and var strength)
                npc.Hit(WorldWrap.NearestImage(impact.Place, npc.Body.Position), impact.Damage * strength);
    }

    /// <summary>How much of an impact someone at a place gets: all of it in the middle, a third at the edge, none beyond.</summary>
    private static float Force(in GiantImpact impact, Vector3 feet)
    {
        var off = WorldWrap.NearestImage(feet, impact.Place) - impact.Place;
        float flat = new Vector2(off.X, off.Z).Length();
        // Those above it, on a wall or a branch, do not feel the ground shake.
        return flat > impact.Radius || off.Y is > 2.5f or < -3.5f ? 0 : 1 - 0.67f * flat / impact.Radius;
    }

    private static Vector2 Away(Vector3 from, Vector3 to)
    {
        var way = new Vector2(to.X - from.X, to.Z - from.Z);
        return way.LengthSquared() > 1e-3f ? Vector2.Normalize(way) : Vector2.UnitX;
    }

    // ---- being hit ----

    public AimHit? Aim(Vector3 eye, Vector3 direction, float maxDistance)
    {
        if (_giants.Raycast(eye, direction, MathF.Min(maxDistance, Combat.Reach + 0.5f), Combat.HitMargin) is not { } hit) return null;
        var tool = _game.Player.IsWalking && hit.Tool is { } wanted
            ? Toolbox.Best(_game.Player.Inventory, _game.Registry).FirstOrDefault(tool => tool.Kind == wanted) ?? Fastest() : null;
        return new AimHit(hit.Distance, 3L << 40 | (uint)(hit.Leg >= 0 ? 100 + hit.Leg : hit.Body), 0, walking => Hit(hit, tool, walking, eye + direction * hit.Distance), Combat.Cooldown,
            $"{hit.Giant.Kind.Name}, {hit.Giant.Health:0}/{hit.Giant.Kind.Health:0} health", Tool: tool);
    }

    private Tool? Fastest() => Toolbox.Best(_game.Player.Inventory, _game.Registry).MaxBy(tool => tool.Speed);

    /// <summary>What one blow with a tool does to a part: more with a better one, and most with the kind made for it.</summary>
    public static float HarmOf(Tool? tool, string? wanted) =>
        tool == null ? 1 : 1 + tool.Speed * (tool.Kind == wanted ? RightTool : WrongTool);

    private void Hit(GiantHit hit, Tool? tool, bool walking, Vector3 at)
    {
        _game.Characters.Punch();
        if (!hit.Giant.Hit(hit.Body, hit.Leg, walking ? HarmOf(tool, hit.Tool) : FlyingHarm)) return;
        Sound(at, Combat.PunchSound);
        Sound(at, hit.Giant.Kind.Sounds.Hurt);
    }

    private void LeaveLoot(Giant giant)
    {
        if (_game.Find<ItemsOnTheGround>() is not { } ground) return;
        foreach (var (item, count) in giant.Kind.Drops)
            if (_game.Registry.TryGetBlockId(item, out ushort id))
                ground.Drop(new ItemStack(id, count), giant.Place + new Vector3(0, 1, 0), new Vector3(Random.Shared.NextSingle() * 4 - 2, 3, Random.Shared.NextSingle() * 4 - 2));
        Dust(giant.Place, 60, 4);
    }

    // ---- what one sees and hears ----

    private void Sound(Vector3 at, string? sound)
    {
        if (sound != null) _game.PlaySound(WorldWrap.NearestImage(at, _game.Player.Camera.Position), sound);
    }

    private void OnBroken(Vector3 block, ushort id)
    {
        if (++_debris <= MostDebris && Vector3.Distance(WorldWrap.NearestImage(block, Feet), Feet) < StepRange)
            _game.Particles.Burst(WorldWrap.NearestImage(block, Feet) + new Vector3(0.5f), _game.Registry.Get(id, BlockDefinitionLoader.Bottom), 6, 2.5f, 4, wet: false);
    }

    // Pieces of the ground at a place.
    private void Dust(Vector3 at, int pieces, float outward)
    {
        ushort ground = _game.World.GetBlockAt((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y - 0.05f), (int)MathF.Floor(at.Z));
        if (ground != 0)
            _game.Particles.Burst(WorldWrap.NearestImage(at, Feet), _game.Registry.Get(ground, BlockDefinitionLoader.Bottom), pieces, outward, 1.5f + outward * 0.6f, wet: false);
    }

    private void FillDraws(List<CharacterDraw> draws, float alpha)
    {
        foreach (var giant in _giants.All)
        {
            if (!_poses.TryGetValue(giant, out var pose)) _poses[giant] = pose = new Matrix4x4[giant.Pose.Parts.Length];
            giant.Pose.Blend(alpha, pose);
            // The pose is turned already, so that a foot stands still while the body turns.
            draws.Add(new CharacterDraw(giant.Kind.Model, Vector3.Lerp(giant.PreviousPlace, giant.Place, alpha), 0, pose, giant.Flash));
        }
    }

    // The one whose health is shown.
    private (string Name, float Share, bool Kneels)? Nearest()
    {
        var nearest = _giants.All.Where(g => g.State is not (GiantState.Dies or GiantState.Gone))
            .Select(g => (Giant: g, Distance: Vector3.Distance(WorldWrap.NearestImage(g.Place, Feet), Feet))).OrderBy(g => g.Distance).FirstOrDefault();
        return nearest.Giant is { } giant && nearest.Distance < Giant.Sight * 1.3f ? (NameOf(giant.Kind), giant.Health / giant.Kind.Health, giant.State == GiantState.Kneels) : null;
    }

    public void Save()
    {
        if (_file == null) return;
        try { _giants.Save(_file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Giants] Could not save: {e.Message}"); }
    }

    public void Exit()
    {
        _game.Player.AimTargets.Remove(this);
        _game.Player.UseHeld -= Use;
        _game.Characters.MoreDraws.Remove(FillDraws);
    }

    /// <summary>The loaded chunks as giants feel them.</summary>
    private sealed class Ground(GameWorld game, Func<bool> breaks) : IGiantGround
    {
        /// <summary>Plants and other things one walks through.</summary>
        private const float Loose = 0.05f;
        // What has something in it, is needed to come back, or stands for a block of a missing mod.
        private readonly HashSet<ushort> _protected = [.. new[] { BlockRoles.Chest, BlockRoles.Furnace, BlockRoles.FurnaceLit, BlockRoles.Bed, BlockRoles.Placeholder }.Select(game.Registry.GetRoleBlock).Where(id => id != 0)];

        /// <summary>Position and id of a block that was just broken.</summary>
        public event Action<Vector3, ushort>? Broken;

        public float? Hardness(int x, int y, int z)
        {
            if (game.World.Provider.GetChunkData(ChunkData.WorldToChunkCoord(x, y, z)) is not { } chunk) return null;
            var (lx, ly, lz) = ChunkData.WorldToLocal(x, y, z);
            ushort block = chunk.GetBlock(lx, ly, lz);
            // Trees that are no blocks fall when a giant walks into them; where it may break nothing, they stop it.
            if (block == 0) return !breaks() && game.World.ExtraSolid?.Invoke(x, y, z) == true ? float.PositiveInfinity : 0;
            var registry = game.Registry;
            if (registry.IsFluid(block)) return 0;
            if (!registry.IsSolid(block)) return breaks() ? Loose : 0;
            return !breaks() || _protected.Contains(block) || !game.Rules.CanBreak(y) ? float.PositiveInfinity : MathF.Max(Loose, registry.GetHardness(block));
        }

        public bool IsFluid(int x, int y, int z) => game.World.IsFluid(x, y, z);
        public float Burns(int x, int y, int z) => game.Registry.GetContactDamage(game.World.GetBlockAt(x, y, z));

        public void Break(int x, int y, int z)
        {
            ushort block = game.World.GetBlockAt(x, y, z);
            if (block == 0 || !breaks()) return;
            game.Rules.Break(x, y, z);
            Broken?.Invoke(new Vector3(x, y, z), block);
        }
    }
}
