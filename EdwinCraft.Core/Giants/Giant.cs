using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Core.Giants;

public enum GiantState
{
    Walks,
    Attacks,
    /// <summary>A leg gave way: it is on its knees for a while.</summary>
    Kneels,
    /// <summary>Nothing holds it, or it jumps.</summary>
    Falls,
    Dies,
    /// <summary>To be taken out of the world.</summary>
    Gone
}

/// <summary>Something heavy came down.</summary>
/// <param name="Damage">Half hearts for whoever stands in the middle.</param>
/// <param name="Strength">Hardness of the hardest block that breaks there.</param>
public readonly record struct GiantImpact(Giant Giant, Vector3 Place, float Radius, float Damage, float Strength);

/// <summary>What a ray hits first: one of the <see cref="GiantKind.Body"/> parts or a leg; the other one is -1.</summary>
public readonly record struct GiantHit(Giant Giant, float Distance, int Body, int Leg)
{
    /// <summary>Kind of tool that does more harm there.</summary>
    public string? Tool => Leg >= 0 ? Giant.Kind.LegTool : Giant.Kind.Body[Body].Tool;
}

/// <summary>
/// A creature many blocks high. Its legs carry it: every foot has a place on the ground (<see cref="GiantLeg"/>,
/// <see cref="Footing"/>), and the body rides over the feet, tilts with the ground, lifts itself over what is in its way and
/// stops when a leg cannot follow. The body never moves into blocks: it goes around them, and when that is no use it breaks them
/// first (<see cref="GiantKind.Strength"/>). Legs can be hit one by one; a broken one no longer carries.
/// Runs on the simulation tick; draws from <see cref="Pose"/>.
/// </summary>
public sealed class Giant
{
    public const float Gravity = 24, Sight = 45;
    /// <summary>Seconds between two looks for a better way.</summary>
    private const float SteerSeconds = 0.25f;
    /// <summary>Seconds without enough legs on the ground until it falls.</summary>
    private const float SlipSeconds = 0.12f;
    private const float DieSeconds = 2.2f, LieSeconds = 3f;
    /// <summary>Blocks it may fall without harm, and the harm of each one more.</summary>
    private const float FreeFall = 5, FallHarm = 5;
    private const float PauseSeconds = 0.5f;

    private readonly IGiantGround _ground;
    private readonly Footing _footing;
    private readonly Demolition _demolition;
    private readonly Random _random;
    private readonly GiantLeg[] _legs;
    private readonly float[] _rest;
    /// <summary>The parts that stay out of blocks as they are posed now, seen from the root: a leaning body needs room, too.</summary>
    private readonly Capsule[] _hull;
    private readonly HashSet<(int X, int Y, int Z)> _cells = [];

    public GiantKind Kind { get; }
    public GiantPose Pose { get; }
    public IReadOnlyList<GiantLeg> Legs => _legs;
    public GiantState State { get; private set; } = GiantState.Walks;
    /// <summary>The middle between its feet, at the height of the ground.</summary>
    public Vector3 Place { get; private set; }
    public Vector3 PreviousPlace { get; private set; }
    public float Yaw { get; private set; }
    public float Health { get; private set; }
    /// <summary>1 right after a hit, fading to 0.</summary>
    public float Flash { get; private set; }
    /// <summary>What it strolls around while nobody is near.</summary>
    public Vector3 Home { get; private set; }
    /// <summary>Whether it is after someone.</summary>
    public bool Hunts { get; private set; }

    /// <summary>A foot came down in a normal step.</summary>
    public event Action<Giant, Vector3>? Stepped;
    public event Action<GiantImpact>? Impacted;
    /// <summary>It has no health left.</summary>
    public event Action<Giant>? Died;
    /// <summary>A leg gave way.</summary>
    public event Action<Giant, GiantLeg>? LegBroke;

    private Vector2 _velocity;
    /// <summary>Where it would go if no leg held it back.</summary>
    private Vector2 _wish;
    /// <summary>Leg that stands too far off for the body to go on: it steps next.</summary>
    private GiantLeg? _holding;
    private float _turn, _heading, _raise, _dip, _crouch = 1, _pitch, _roll, _work, _slip, _steer, _blocked, _time, _stroll, _pause;
    private Vector2 _lean;
    private bool _through, _halt;
    private Vector3? _wander;
    private GiantAttack? _attack;
    private GiantLeg? _striking;
    private Vector3 _spot, _flight;
    private float _fallTop;

    public Giant(GiantKind kind, Vector3 place, float yaw, IGiantGround ground, Demolition demolition, Random random)
    {
        (Kind, Place, PreviousPlace, Home, Yaw, _heading) = (kind, place, place, place, yaw, yaw);
        (_ground, _demolition, _random) = (ground, demolition, random);
        _footing = new Footing(ground);
        Pose = new GiantPose(kind);
        Health = kind.Health;
        _legs = [.. kind.Legs.Select(leg => new GiantLeg(leg) { Health = kind.LegHealth })];
        _rest = new float[kind.Attacks.Count];
        _hull = new Capsule[kind.Body.Count(b => b.Hull)];
        PlantFeet();
        UpdatePose(0);
        UpdatePose(0); // So that the pose before is one of this place, too.
    }

    // ---- shape ----

    private Quaternion Facing => GiantPose.Facing(Yaw, _pitch, _roll);
    private Vector3 Root => RootAt(Place, _raise);

    private Vector3 RootAt(Vector3 place, float raise) =>
        place + new Vector3(_lean.X, Kind.RootAt.Y * Kind.Scale * Kind.Stand * _crouch + raise - _dip, _lean.Y);

    private Vector3 Hip(GiantLeg leg, Vector3 root) => GiantPose.InWorld(Kind, leg.Kind.Hip, root, Facing);

    /// <summary>Longest way from the hip to the ground under the foot.</summary>
    private float Length(GiantLeg leg) =>
        (Vector3.Distance(leg.Kind.Hip, leg.Kind.Knee) + Vector3.Distance(leg.Kind.Knee, leg.Kind.Foot)) * Kind.Scale * TwoBones.Stretch;

    private Vector3 AnkleOf(GiantLeg leg) => new(0, leg.Kind.Ankle * Kind.Scale, 0);

    /// <summary>How far the body goes down, bending its knees, so that a foot far away still reaches the ground.</summary>
    private float MostDip => Kind.RootAt.Y * Kind.Scale * Kind.Stand * 0.22f;

    // How much lower the hip must be for the foot to reach a place; more than MostDip when no bending helps.
    private float DipFor(GiantLeg leg, Vector3 foot, Vector3 hip)
    {
        float length = Length(leg), flat = FlatDistance(foot, hip), up = length * length - flat * flat;
        return up <= 0 ? float.MaxValue : MathF.Max(0, hip.Y - foot.Y - AnkleOf(leg).Y - MathF.Sqrt(up));
    }

    // Where the foot is when the giant stands at ease.
    private Vector3 Ideal(GiantLeg leg, Vector3 place, float yaw) =>
        place + Vector3.Transform(new Vector3(leg.Kind.Foot.X, 0, leg.Kind.Foot.Z) * Kind.Scale, Quaternion.CreateFromYawPitchRoll(yaw, 0, 0));

    /// <summary>All that can be hit, bumped into or drawn as an outline, where it is now.</summary>
    public IEnumerable<(Capsule Shape, int Body, int Leg)> Shapes()
    {
        for (int i = 0; i < Kind.Body.Count; i++)
        {
            var b = Kind.Body[i];
            yield return (Pose.Around(b.Part, b.From, b.To, b.Radius, Place), i, -1);
        }
        for (int i = 0; i < _legs.Length; i++)
        {
            var k = _legs[i].Kind;
            yield return (Pose.Around(k.Upper, k.Hip, k.Knee, k.Radius, Place), -1, i);
            yield return (Pose.Around(k.Lower, k.Knee, k.Foot, k.Radius, Place), -1, i);
        }
    }

    public GiantHit? Raycast(Vector3 origin, Vector3 direction, float limit, float margin)
    {
        if (State is GiantState.Dies or GiantState.Gone) return null;
        GiantHit? best = null;
        foreach (var (shape, body, leg) in Shapes())
            if ((shape with { Radius = shape.Radius + margin }).Raycast(origin, direction, best?.Distance ?? limit) is { } distance)
                best = new(this, distance, body, leg);
        return best;
    }

    // ---- harm ----

    /// <summary>
    /// Takes a hit with the given harm. The part decides what it does: armour lets little through, the head takes more, and a leg gives
    /// way after enough of them.
    /// </summary>
    public bool Hit(int body, int leg, float harm)
    {
        if (State is GiantState.Dies or GiantState.Gone || harm <= 0) return false;
        Flash = 1;
        if (leg >= 0)
        {
            HurtLeg(_legs[leg], harm);
            harm *= 0.5f;
        }
        else harm *= Kind.Body[body].Damage;
        Hurt(harm);
        return true;
    }

    private void Hurt(float harm)
    {
        if (State is GiantState.Dies or GiantState.Gone) return;
        Health = MathF.Max(0, Health - harm);
        if (Health > 0) return;
        Die();
    }

    private void Die()
    {
        Health = 0;
        (State, _time, _attack, _striking, _velocity) = (GiantState.Dies, 0, null, null, default);
        Pose.Play("die");
        Died?.Invoke(this);
    }

    private void HurtLeg(GiantLeg leg, float harm)
    {
        if (leg.Broken) return;
        // On its knees the legs are safe; it is the rest that is within reach then.
        if (State == GiantState.Kneels) return;
        leg.Health -= harm;
        if (!leg.Broken) return;
        LegBroke?.Invoke(this, leg);
        if (Kind.KneelSeconds > 0)
        {
            if (State == GiantState.Falls) leg.Health = 1;
            else
            {
                (State, _time, _attack, _striking, _velocity) = (GiantState.Kneels, Kind.KneelSeconds, null, null, default);
                Pose.Play("kneel");
            }
            return;
        }
        leg.Put(leg.Foot, false);
        if (leg == _striking) EndAttack();
        if (_legs.Count(l => !l.Broken) < Kind.LeastLegs) Die();
    }

    /// <summary>Each lost leg makes it slower.</summary>
    private float Fitness => (float)_legs.Count(l => !l.Broken) / _legs.Length;

    // ---- the step of the simulation ----

    /// <param name="target">Feet of the one it is after; null when there is nobody.</param>
    public void Tick(float seconds, Vector3? target)
    {
        PreviousPlace = Place;
        Flash = MathF.Max(0, Flash - seconds * 3);
        // Where the world is not loaded there is nothing to stand on yet.
        if (State == GiantState.Gone || !Known(Place))
        {
            UpdatePose(0);
            return;
        }
        for (int i = 0; i < _rest.Length; i++) _rest[i] = MathF.Max(0, _rest[i] - seconds);
        _pause = MathF.Max(0, _pause - seconds);
        Hunts = target is { } t && Vector3.Distance(t, Place) < Sight && State != GiantState.Dies;
        Burn(seconds);
        switch (State)
        {
            case GiantState.Walks: Walk(seconds, Hunts ? target : null); break;
            case GiantState.Attacks: Attack(seconds, Hunts ? target : null); break;
            case GiantState.Falls: Fall(seconds); break;
            case GiantState.Kneels:
                Ease(ref _crouch, Kind.Kneel, 3, seconds);
                Settle(seconds);
                if ((_time -= seconds) > 0) break;
                foreach (var leg in _legs) if (leg.Broken) leg.Health = Kind.LegHealth * 0.6f;
                State = GiantState.Walks;
                break;
            case GiantState.Dies:
                _time += seconds;
                Ease(ref _crouch, 0.3f, 2.2f, seconds);
                Curl(seconds);
                if (_time >= DieSeconds && _time - seconds < DieSeconds) Impacted?.Invoke(new(this, Place, Kind.Reach * 0.6f, 0, Footing.Trample));
                if (_time > DieSeconds + LieSeconds) State = GiantState.Gone;
                break;
        }
        UpdatePose(seconds);
        TrampleLegs();
    }

    private bool Known(Vector3 at) => _ground.Hardness(Floor(at.X), Floor(at.Y + 0.5f), Floor(at.Z)) != null;

    private void Burn(float seconds)
    {
        foreach (var leg in _legs)
        {
            if (leg.Broken || leg.Swinging || _ground.Burns(Floor(leg.Foot.X), Floor(leg.Foot.Y + 0.1f), Floor(leg.Foot.Z)) is not (> 0 and var burns)) continue;
            Flash = MathF.Max(Flash, 0.5f);
            HurtLeg(leg, burns * seconds * 0.5f);
            Hurt(burns * seconds * 0.5f);
        }
    }

    private void Walk(float seconds, Vector3? target)
    {
        Ease(ref _crouch, 1, 2.5f, seconds);
        if (target is { } prey && _pause <= 0 && TryAttack(prey)) return;

        var goal = target ?? Stroll(seconds);
        float speed = 0;
        var way = goal is { } g ? new Vector2(g.X - Place.X, g.Z - Place.Z) : default;
        float near = target != null ? StopDistance : 1.5f;
        if (way.Length() > near)
        {
            if ((_steer -= seconds) <= 0)
            {
                _steer = SteerSeconds;
                Steer(way);
            }
            float off = MathF.Abs(Npc.AngleDifference(Yaw, _heading));
            if (!_halt && off < 1.2f) speed = Kind.WalkSpeed * MathF.Cos(off) * Fitness * (target != null ? 1 : 0.6f);
        }
        else if (target != null) _heading = CharacterAnimator.YawOf(way.X, way.Y);
        else _wander = null;
        Move(seconds, speed);
        Pose.Play(_velocity.Length() > 0.3f ? "walk" : "idle");
    }

    /// <summary>How near it goes to someone: near enough for its shortest attack.</summary>
    private float StopDistance => Kind.Attacks.Where(a => a.Kind != GiantAttackKind.Leap).Select(a => a.To * 0.7f).DefaultIfEmpty(3).Min();

    // Now here, now there around its home.
    private Vector3? Stroll(float seconds)
    {
        if ((_stroll -= seconds) > 0) return _wander;
        _stroll = 5 + _random.NextSingle() * 8;
        if (_random.NextSingle() < 0.35f) return _wander = null;
        var (sin, cos) = MathF.SinCos(_random.NextSingle() * MathF.Tau);
        return _wander = Home + new Vector3(sin, 0, cos) * (4 + _random.NextSingle() * 16);
    }

    // ---- the way ----

    private static readonly float[] Detours = [0, 0.45f, -0.45f, 0.9f, -0.9f, 1.4f, -1.4f, 2, -2];
    /// <summary>Costs of a way on which it gets stuck, and of one through blocks it can break.</summary>
    private const float Stuck = 12, Breaking = 2.5f;
    /// <summary>Seconds it keeps to the side on which it began to go around something, and the costs of changing its mind.</summary>
    private const float SideSeconds = 5, OtherSide = 6;
    private float _side, _sideFor;

    // Looks a few steps ahead in several directions and takes the one that costs least.
    private void Steer(Vector2 way)
    {
        float straight = CharacterAnimator.YawOf(way.X, way.Y), least = float.MaxValue, chosen = 0;
        if ((_sideFor -= SteerSeconds) <= 0) _side = 0;
        foreach (float detour in Detours)
        {
            float yaw = straight + detour, cost = MathF.Abs(detour) * 1.5f + MathF.Abs(Npc.AngleDifference(_heading, yaw)) * 0.4f;
            if (detour * _side < 0) cost += OtherSide;
            bool through = false;
            var direction = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
            float y = Place.Y;
            for (int step = 1; step <= 3 && cost < least; step++)
            {
                float ahead = MathF.Min(step * 2.2f, way.Length());
                var at = Place + direction * ahead;
                float weight = 1.3f - step * 0.3f;
                if (_footing.Height(at.X, at.Z, y + Kind.Climb, Kind.Climb * 2 + 1) is { } ground)
                {
                    cost += MathF.Abs(ground - y) * 0.25f * weight;
                    y = ground;
                    if (_ground.Burns(Floor(at.X), Floor(y), Floor(at.Z)) > 0) cost += Stuck * 2 * weight;
                    else if (_ground.IsFluid(Floor(at.X), Floor(y + 1), Floor(at.Z))) cost += 2 * weight;
                }
                // Neither a wall, which the body finds, nor a step it can take: a cliff or the edge of the loaded world.
                else if (!_footing.Holds(Floor(at.X), Floor(y + Kind.Climb), Floor(at.Z))) cost += Stuck * weight;
                float hardest = Obstacle(at with { Y = y }, yaw);
                if (hardest <= 0) continue;
                through = true;
                cost += (hardest <= Kind.Strength ? Breaking : Stuck) * weight;
            }
            if (cost >= least) continue;
            (least, _heading, _through, chosen) = (cost, Npc.AngleDifference(0, yaw), through, detour);
        }
        if (chosen != 0) (_side, _sideFor) = (MathF.Sign(chosen), SideSeconds);
        _halt = least >= Stuck;
    }

    // Hardness of the hardest block the body would be in at a place, however far it lifts itself.
    private float Obstacle(Vector3 place, float yaw)
    {
        if (!Collides(place, yaw, _raise)) return 0;
        for (float raise = 0; raise <= Kind.Raise; raise += 0.5f)
            if (!Collides(place, yaw, raise)) return 0;
        return Hardest();
    }

    private float Hardest()
    {
        float hardest = 0;
        foreach (var (x, y, z) in _cells) hardest = MathF.Max(hardest, _ground.Hardness(x, y, z) ?? float.PositiveInfinity);
        return hardest;
    }

    // Whether the body would touch blocks that stop it, which are in _cells then.
    private bool Collides(Vector3 place, float yaw, float raise)
    {
        _cells.Clear();
        var root = RootAt(place, raise);
        var facing = GiantPose.Facing(yaw, _pitch, _roll);
        foreach (var part in _hull)
            _footing.Collect(part with { From = root + Vector3.Transform(part.From, facing), To = root + Vector3.Transform(part.To, facing) }, _cells);
        foreach (var (x, y, z) in _cells) if (_ground.Hardness(x, y, z) > Footing.Trample) return true;
        return false;
    }

    // ---- moving ----

    private void Move(float seconds, float speed)
    {
        float turn = Math.Clamp(Npc.AngleDifference(Yaw, _heading), -Kind.Turn * seconds, Kind.Turn * seconds);
        var forward = new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw));
        // Heavy things need time to get going and to stop.
        _wish = forward * speed;
        _velocity += (_wish - _velocity) * MathF.Min(1, 4 * seconds);
        if (_velocity.LengthSquared() < 1e-4f) _velocity = default;
        var next = Place + new Vector3(_velocity.X, 0, _velocity.Y) * seconds;
        float yaw = Npc.AngleDifference(0, Yaw + turn);

        // A leg that stands still and cannot follow holds the body back.
        _holding = Overstretched(next, yaw);
        if (_holding != null)
        {
            next = Place;
            _velocity *= 0.5f;
            _turn = turn / MathF.Max(seconds, 1e-4f);
            if (Overstretched(next, yaw) != null) yaw = Yaw;
        }
        if (next != Place || yaw != Yaw || _raise > 0) MoveBody(next, yaw, seconds);
        Settle(seconds);
    }

    private GiantLeg? Overstretched(Vector3 place, float yaw)
    {
        var root = RootAt(place, _raise);
        var facing = GiantPose.Facing(yaw, _pitch, _roll);
        foreach (var leg in _legs)
        {
            if (!leg.Stands || leg.Broken) continue;
            // Bending the knees may help, and so does every step nearer to the foot.
            float now = FlatDistance(leg.Foot, Hip(leg, Root)), then = FlatDistance(leg.Foot, GiantPose.InWorld(Kind, leg.Kind.Hip, root, facing));
            if (then > now + 1e-4f && _dip + DipFor(leg, leg.Foot, GiantPose.InWorld(Kind, leg.Kind.Hip, root, facing)) > MostDip) return leg;
        }
        return null;
    }

    // Goes there if the body has room, lifting itself or breaking its way if need be.
    private void MoveBody(Vector3 next, float yaw, float seconds)
    {
        float turn = _holding != null ? _turn : Npc.AngleDifference(Yaw, yaw) / MathF.Max(seconds, 1e-4f), lower = MathF.Max(0, _raise - seconds);
        // A little lower than now, as now, and then higher and higher.
        for (float raise = lower; raise <= Kind.Raise + 0.01f; raise = raise < _raise ? _raise : raise + 0.25f)
        {
            if (Collides(next, yaw, raise)) continue;
            Crush();
            if (raise > _raise + 0.01f)
            {
                // It lifts itself first and goes on when it is high enough.
                _raise = MathF.Min(raise, _raise + 2.5f * seconds);
                if (raise > _raise + 0.05f) return;
            }
            else _raise = raise;
            (Place, Yaw, _turn, _blocked) = (next, yaw, turn, 0);
            return;
        }
        // No room. Blocks it is in already, because someone put them there, have to go in any case.
        bool stuck = Collides(Place, Yaw, _raise);
        if (!stuck) Collides(next, yaw, _raise);
        if ((_through || stuck || _blocked > 1.5f) && Hardest() is var hardest && (stuck || hardest <= Kind.Strength)) Plough(seconds);
        _blocked += seconds;
        _velocity *= MathF.Max(0, 1 - 8 * seconds);
        _turn = 0;
        if (stuck) BackOff(seconds);
        if (_blocked > 0.6f) _steer = MathF.Min(_steer, 0.05f);
    }

    // Out of blocks it cannot break: its own swaying can bring it a little into them.
    private void BackOff(float seconds)
    {
        if (!Collides(Place, Yaw, _raise)) return;
        Vector2 away = default;
        foreach (var (x, y, z) in _cells)
            if (_ground.Hardness(x, y, z) > Footing.Trample) away += new Vector2(Place.X - x - 0.5f, Place.Z - z - 0.5f);
        if (away.LengthSquared() < 0.01f) return;
        away = Vector2.Normalize(away) * Kind.WalkSpeed * 0.5f * seconds;
        Place += new Vector3(away.X, 0, away.Y);
    }

    // Leaves and the like in the way of the body, which are in _cells.
    private void Crush()
    {
        foreach (var (x, y, z) in _cells) if (_ground.Hardness(x, y, z) is > 0 and <= Footing.Trample) _ground.Break(x, y, z);
    }

    // Breaks what is in _cells, the softest first and the harder the slower.
    private void Plough(float seconds)
    {
        _work = MathF.Min(_work + Kind.Power * seconds, Kind.Power);
        foreach (var (x, y, z) in _cells.OrderBy(c => _ground.Hardness(c.X, c.Y, c.Z) ?? float.PositiveInfinity).ThenByDescending(c => c.Y))
        {
            if (_ground.Hardness(x, y, z) is not { } hardness || hardness > Kind.Strength || hardness > _work) break;
            _work -= hardness;
            _ground.Break(x, y, z);
        }
    }

    // What a leg sweeps through on its way. Harder blocks it avoided when it chose its foothold.
    private void TrampleLegs()
    {
        foreach (var leg in _legs)
        {
            if (!leg.Swinging) continue;
            _cells.Clear();
            var k = leg.Kind;
            _footing.Collect(Pose.Around(k.Lower, k.Knee, k.Foot, k.Radius * 0.8f, Place), _cells);
            Crush();
        }
    }

    // ---- legs ----

    // The feet follow the body, and the body the feet.
    private void Settle(float seconds)
    {
        foreach (var leg in _legs)
        {
            if (leg.Broken && State != GiantState.Kneels)
            {
                Trail(leg);
                continue;
            }
            if (leg.Swinging)
            {
                if (!leg.Advance(seconds)) continue;
                Land(leg);
            }
            else if (_ground.Hardness(Floor(leg.Foot.X), Floor(leg.Foot.Y - 0.1f), Floor(leg.Foot.Z)) != null)
                leg.Stands = _footing.Holds(Floor(leg.Foot.X), Floor(leg.Foot.Y - 0.1f), Floor(leg.Foot.Z));
        }
        if (_striking == null) TakeSteps();
        TurnKnees(seconds);

        // Height, tilt and lean of the body come from the feet, one that swings counting where it will stand.
        float sum = 0, lowest = float.MaxValue, count = 0;
        Vector2 lean = default;
        float standing = 0;
        foreach (var leg in _legs)
        {
            if (leg.Broken && State != GiantState.Kneels || leg == _striking || !leg.Stands && !leg.Swinging) continue;
            float y = leg.Goal.Y;
            (sum, lowest, count) = (sum + y, MathF.Min(lowest, y), count + 1);
            if (!leg.Stands) continue;
            lean += new Vector2(leg.Foot.X - Place.X, leg.Foot.Z - Place.Z);
            standing++;
        }
        if (count > 0)
        {
            float height = _legs.Length > 3 ? sum / count : (sum / count + lowest) / 2;
            float y = Place.Y;
            Ease(ref y, height, 5, seconds);
            Place = Place with { Y = y };
        }
        // Without the dip there is now.
        float dip = 0;
        foreach (var leg in _legs)
            if (leg.Stands && !leg.Broken && leg != _striking) dip = MathF.Max(dip, DipFor(leg, leg.Foot, Hip(leg, Root) + new Vector3(0, _dip, 0)));
        dip = MathF.Min(dip, MostDip);
        Ease(ref _dip, dip, dip > _dip ? 14 : 4, seconds);
        var leaning = standing > 0 ? lean / standing * Kind.Sway : default;
        var upright = _lean;
        bool free = !Collides(Place, Yaw, _raise);
        _lean += (leaning - _lean) * MathF.Min(1, 5 * seconds);
        if (free && _lean != upright && Collides(Place, Yaw, _raise)) _lean = upright;
        Tilt(seconds);

        bool holds = standing >= Kind.LeastLegs || _legs.Any(l => l.Swinging);
        _slip = holds ? 0 : _slip + seconds;
        if (_slip > SlipSeconds) StartFall(default);
    }

    private void Land(GiantLeg leg)
    {
        leg.Stands = _footing.Holds(Floor(leg.Foot.X), Floor(leg.Foot.Y - 0.1f), Floor(leg.Foot.Z));
        // Crops, flowers and leaves under it.
        _cells.Clear();
        _footing.Collect(new(leg.Foot + new Vector3(0, 0.3f, 0), leg.Foot + new Vector3(0, 0.5f, 0), leg.Kind.Radius * Kind.Scale), _cells);
        Crush();
        if (leg == _striking)
        {
            _striking = null;
            if (_attack is { } attack) Impacted?.Invoke(new(this, leg.Foot, attack.Radius, attack.Damage, attack.Strength));
        }
        else Stepped?.Invoke(this, leg.Foot);
    }

    private void TakeSteps()
    {
        float limit = Kind.StepLength * 0.35f;
        int? group = null;
        bool mayJoin = true;
        foreach (var leg in _legs)
        {
            if (leg.Broken && State != GiantState.Kneels) continue;
            if (leg.Swinging)
            {
                group = leg.Kind.Group;
                mayJoin &= leg.Progress < 0.35f;
            }
            // Nothing under it: it looks for something at once, whoever else is stepping.
            else if (!leg.Stands) Step(leg, limit: 0);
        }
        if (group is { } swinging)
        {
            if (mayJoin) StepGroup(swinging, limit * 0.4f);
            return;
        }
        // The foot farthest off goes first. When there is no better place for it, another one has to make way.
        foreach (var leg in _legs.Where(l => l.Stands && !l.Broken).OrderByDescending(l => l == _holding ? float.MaxValue : Need(l)))
        {
            if (leg != _holding && Need(leg) < limit) break;
            if (StepGroup(leg.Kind.Group, limit * 0.4f)) break;
        }
    }

    // Lets the legs of a group step that need to; false when none did. The others have to carry the giant meanwhile.
    private bool StepGroup(int group, float limit)
    {
        if (_legs.Count(l => l.Stands && l.Kind.Group != group) < Math.Min(Kind.LeastLegs, _legs.Count(l => !l.Broken && l.Kind.Group != group))) return false;
        bool any = false;
        foreach (var leg in _legs)
            if (!leg.Broken && leg.Stands && leg.Kind.Group == group) any |= Step(leg, leg == _holding ? 0 : limit);
        return any;
    }

    // Two legs must both reach the ground, so the body follows the lower one; many legs carry it in the middle.
    private float Yields => _legs.Length > 3 ? 0.2f : 0.75f;

    // Feet that are taken: legs must not stand on each other or cross.
    private IEnumerable<Vector3> Others(GiantLeg leg) => _legs.Where(l => l != leg && (l.Stands || l.Swinging)).Select(l => l.Goal);

    private float Need(GiantLeg leg)
    {
        var off = leg.Foot - Ideal(leg, Place, Yaw);
        return new Vector2(off.X, off.Z).Length();
    }

    private bool Step(GiantLeg leg, float limit)
    {
        if (Need(leg) < limit) return false;
        // Where the body will be in the middle of the time the foot then stands.
        float ahead = Kind.StepSeconds * 1.5f;
        var flat = _holding == null ? _velocity : _wish * 0.6f;
        var velocity = new Vector3(flat.X, 0, flat.Y);
        var wanted = Ideal(leg, Place + velocity * ahead, Yaw + _turn * ahead);
        var root = RootAt(Place + velocity * Kind.StepSeconds, _raise);
        var place = _footing.Find(wanted, Hip(leg, root) - AnkleOf(leg) + new Vector3(0, _dip - MostDip * 0.7f, 0), Length(leg) * 0.97f, Kind.StepLength * 1.2f, leg.Kind.Radius * Kind.Scale, Kind.Climb, Yields, Others(leg));
        if (place is not { } goal)
        {
            // No ground there: the body must not go on, and the next look for a way is due.
            _velocity *= 0.8f;
            _steer = MathF.Min(_steer, 0.05f);
            return false;
        }
        // Not on the spot: a foot that stands well stays.
        if (leg.Stands && Vector3.Distance(goal, leg.Foot) < 0.3f) return false;
        leg.Step(goal, Kind.StepSeconds, _footing.Highest(leg.Foot, goal, Kind.Climb) + Kind.StepLift);
        return true;
    }

    // Turns a knee outwards or inwards when the leg would be in blocks.
    private void TurnKnees(float seconds)
    {
        for (int i = 0; i < _legs.Length; i++)
        {
            var leg = _legs[i];
            // One leg per tick is enough.
            if (i == _nextKnee)
            {
                int least = int.MaxValue;
                foreach (float swivel in Swivels)
                {
                    var hip = Hip(leg, Root);
                    var foot = leg.Foot + AnkleOf(leg);
                    var knee = GiantPose.Knee(leg.Kind, hip, ref foot, Facing, swivel, Kind.Scale);
                    int blocked = _footing.Blocked(hip, knee) + _footing.Blocked(knee, foot + new Vector3(0, 0.3f, 0));
                    if (blocked < least) (least, leg.SwivelGoal) = (blocked, swivel);
                }
            }
            leg.Swivel += (leg.SwivelGoal - leg.Swivel) * MathF.Min(1, 6 * seconds);
        }
        _nextKnee = (_nextKnee + 1) % _legs.Length;
    }

    private static readonly float[] Swivels = [0, 0.4f, -0.4f, 0.8f, -0.8f];
    private int _nextKnee;

    private void Tilt(float seconds)
    {
        float pitch = 0, roll = 0;
        if (_legs.Length > 3)
        {
            // Slope of the plane through the feet, along and across the body.
            float zy = 0, zz = 0, xy = 0, xx = 0;
            foreach (var leg in _legs)
            {
                if (leg.Broken || !leg.Stands && !leg.Swinging) continue;
                float x = leg.Kind.Foot.X * Kind.Scale, z = leg.Kind.Foot.Z * Kind.Scale, y = leg.Goal.Y - Place.Y;
                (zy, zz, xy, xx) = (zy + z * y, zz + z * z, xy + x * y, xx + x * x);
            }
            if (zz > 0) pitch = -MathF.Atan(zy / zz) * 0.8f;
            if (xx > 0) roll = MathF.Atan(xy / xx) * 0.8f;
        }
        _pitch += (Math.Clamp(pitch, -0.6f, 0.6f) - _pitch) * MathF.Min(1, 4 * seconds);
        _roll += (Math.Clamp(roll, -0.6f, 0.6f) - _roll) * MathF.Min(1, 4 * seconds);
    }

    // A leg that no longer carries hangs, drawn in, beside the body.
    private void Trail(GiantLeg leg)
    {
        var hip = Hip(leg, Root);
        var out_ = Ideal(leg, Place, Yaw) - Place;
        var hanging = hip + new Vector3(out_.X, 0, out_.Z) * 0.3f - new Vector3(0, Length(leg) * 0.35f, 0);
        leg.Put(Vector3.Lerp(leg.Foot, hanging, 0.12f), false);
    }

    private void Curl(float seconds)
    {
        foreach (var leg in _legs)
        {
            // With two legs it sinks onto its knees where it stands; more legs draw in like a dead spider's.
            if (_legs.Length <= 3)
            {
                if (leg.Swinging) leg.Advance(seconds);
                continue;
            }
            var hip = Hip(leg, Root);
            var out_ = Ideal(leg, Place, Yaw) - Place;
            var drawn = new Vector3(hip.X + out_.X * 0.25f, Place.Y + 0.3f, hip.Z + out_.Z * 0.25f);
            leg.Put(Vector3.Lerp(leg.Foot, drawn, MathF.Min(1, 2.2f * seconds)), false);
        }
        Tilt(seconds);
    }

    private void PlantFeet()
    {
        foreach (var leg in _legs)
        {
            if (leg.Broken) continue;
            var wanted = Ideal(leg, Place, Yaw);
            var place = _footing.Find(wanted, Hip(leg, Root) - AnkleOf(leg), Length(leg), Kind.StepLength * 1.5f, leg.Kind.Radius * Kind.Scale, Kind.Climb, Yields, Others(leg));
            leg.Put(place ?? wanted, place != null);
        }
    }

    // ---- falling and jumping ----

    private void StartFall(Vector3 velocity)
    {
        (State, _flight, _fallTop, _slip, _striking) = (GiantState.Falls, velocity, Place.Y, 0, null);
        Pose.Play("fall");
    }

    private void Fall(float seconds)
    {
        _flight.Y = MathF.Max(_flight.Y - Gravity * seconds, -45);
        var next = Place + _flight * seconds;
        if (!Known(next)) return;
        _raise = MathF.Max(0, _raise - seconds);
        // In the air it breaks what it can and is stopped by the rest.
        if (Collides(next, Yaw, _raise))
        {
            if (Hardest() <= Kind.Strength) foreach (var (x, y, z) in _cells) _ground.Break(x, y, z);
            else
            {
                (_flight.X, _flight.Z) = (0, 0);
                next = Place with { Y = next.Y };
                if (Collides(next, Yaw, _raise))
                {
                    TouchDown(Place.Y);
                    return;
                }
            }
        }
        _fallTop = MathF.Max(_fallTop, next.Y);
        int down = 0;
        float ground = 0;
        foreach (var leg in _legs)
        {
            var foot = Ideal(leg, next, Yaw);
            leg.Put(leg.Broken ? leg.Foot + (next - Place) : foot - new Vector3(0, 0.25f, 0), false);
            if (_flight.Y > 0 || leg.Broken) continue;
            if (_footing.Height(foot.X, foot.Z, Place.Y + 1.01f, 2 + Place.Y - next.Y) is not { } y || y < next.Y) continue;
            (down, ground) = (down + 1, ground + y);
        }
        Place = next;
        if (down >= Math.Max(Kind.LeastLegs, _legs.Length / 2)) TouchDown(ground / down);
        else if (Place.Y < -1000) State = GiantState.Gone;
    }

    private void TouchDown(float ground)
    {
        Place = Place with { Y = ground };
        float fallen = _fallTop - ground;
        State = GiantState.Walks;
        (_flight, _velocity, _crouch) = (default, default, MathF.Min(_crouch, 0.75f));
        PlantFeet();
        if (_attack is { } leap)
        {
            // It meant to do that, so it does not hurt itself.
            Impacted?.Invoke(new(this, Place, leap.Radius, leap.Damage, leap.Strength));
            EndAttack();
            return;
        }
        if (fallen > 1.5f) Impacted?.Invoke(new(this, Place, MathF.Min(Kind.Reach, 1 + fallen * 0.25f), MathF.Min(10, fallen), MathF.Min(Kind.Strength, 0.4f + fallen * 0.08f)));
        if (fallen > FreeFall)
        {
            Flash = 1;
            Hurt((fallen - FreeFall) * FallHarm);
        }
    }

    // ---- attacks ----

    private bool TryAttack(Vector3 prey)
    {
        var way = new Vector2(prey.X - Place.X, prey.Z - Place.Z);
        float distance = way.Length(), off = MathF.Abs(Npc.AngleDifference(Yaw, CharacterAnimator.YawOf(way.X, way.Y)));
        for (int i = 0; i < Kind.Attacks.Count; i++)
        {
            var attack = Kind.Attacks[i];
            if (_rest[i] > 0 || distance < attack.From || distance > attack.To) continue;
            // Someone on a tower or deep in a hole is out of reach.
            if (MathF.Abs(prey.Y - Place.Y) > (attack.Kind == GiantAttackKind.Leap ? 6 : Kind.Climb + 1)) continue;
            if (attack.Kind != GiantAttackKind.Stamp && off > 0.5f) continue;
            if (_legs.Any(l => l.Swinging)) continue;
            GiantLeg? leg = null;
            if (attack.Kind == GiantAttackKind.Stamp)
            {
                if (_legs.Count(l => l.Stands) <= Kind.LeastLegs) continue;
                leg = _legs.Where(l => l.Stands && !l.Broken && FlatDistance(Hip(l, Root), prey) < Length(l) * 0.85f).MinBy(l => FlatDistance(l.Foot, prey));
                if (leg == null) continue;
            }
            (State, _attack, _time, _spot, _striking, _velocity, _turn) = (GiantState.Attacks, attack, 0, prey, leg, default, 0);
            _rest[i] = attack.Seconds + attack.Rest;
            leg?.Strike(OnGround(leg, prey), attack.WindUp, leg.Foot.Y + Kind.StepLift * 2.2f);
            Pose.Restart(attack.Kind.ToString().ToLowerInvariant());
            return true;
        }
        return false;
    }

    private static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    // The ground at a place, as near to it as the leg reaches.
    private Vector3 OnGround(GiantLeg leg, Vector3 at)
    {
        var hip = Hip(leg, Root) - AnkleOf(leg);
        float down = hip.Y - at.Y, reach = Length(leg) * 0.96f, flat = MathF.Sqrt(MathF.Max(0.1f, reach * reach - down * down));
        var off = new Vector2(at.X - hip.X, at.Z - hip.Z);
        if (off.Length() > flat) off *= flat / off.Length();
        var place = new Vector3(hip.X + off.X, at.Y, hip.Z + off.Y);
        return place with { Y = _footing.Height(place.X, place.Z, at.Y + 1.5f, 4) ?? leg.Foot.Y };
    }

    private void Attack(float seconds, Vector3? target)
    {
        if (_attack is not { } attack)
        {
            State = GiantState.Walks;
            return;
        }
        float before = _time;
        _time += seconds;
        // It takes aim in the first half; who then runs gets away.
        if (_time < attack.WindUp * 0.55f && target is { } prey)
        {
            _spot = prey;
            var way = prey - Place;
            if (attack.Kind != GiantAttackKind.Stamp)
            {
                float yaw = Yaw + Math.Clamp(Npc.AngleDifference(Yaw, CharacterAnimator.YawOf(way.X, way.Z)), -Kind.Turn * seconds, Kind.Turn * seconds);
                if (!Collides(Place, yaw, _raise)) (Yaw, _heading) = (Npc.AngleDifference(0, yaw), yaw);
            }
            if (_striking is { } leg) leg.Aim(OnGround(leg, prey));
        }
        bool down = _time > attack.WindUp * 0.5f && _time < attack.WindUp + (attack.Seconds - attack.WindUp) * 0.45f;
        Ease(ref _crouch, down ? attack.Kind == GiantAttackKind.Leap ? 0.6f : attack.Crouch : 1, 6, seconds);
        Settle(seconds);
        if (State != GiantState.Attacks) return;
        if (before < attack.WindUp && _time >= attack.WindUp)
        {
            if (attack.Kind == GiantAttackKind.Slam)
            {
                _spot = Struck(attack);
                Impacted?.Invoke(new(this, _spot, attack.Radius, attack.Damage, attack.Strength));
            }
            else if (attack.Kind == GiantAttackKind.Leap)
            {
                const float air = 0.95f;
                var way = _spot - Place;
                StartFall(new Vector3(way.X / air, way.Y / air + Gravity * air / 2, way.Z / air));
                return;
            }
        }
        if (_time >= attack.Seconds) EndAttack();
    }

    // Where the fist comes down: on the ground before it, as near to its aim as the arm reaches.
    private Vector3 Struck(GiantAttack attack)
    {
        var way = new Vector2(_spot.X - Place.X, _spot.Z - Place.Z);
        float distance = Math.Clamp(way.Length(), attack.From, attack.To);
        way = way.LengthSquared() > 0.01f ? Vector2.Normalize(way) * distance : new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw)) * distance;
        var at = new Vector3(Place.X + way.X, _spot.Y, Place.Z + way.Y);
        return at with { Y = _footing.Height(at.X, at.Z, Place.Y + Kind.Climb + 1, Kind.Climb * 2 + 2) ?? Place.Y };
    }

    private void EndAttack()
    {
        (_attack, _striking, _pause) = (null, null, PauseSeconds);
        if (State == GiantState.Attacks) State = GiantState.Walks;
    }

    // ---- the rest ----

    private void UpdatePose(float seconds)
    {
        (GiantArm, Vector3, float)? arm = null;
        if (_attack is { Arm: { } reaching } attack)
        {
            float rise = Math.Clamp((_time - attack.WindUp * 0.75f) / (attack.WindUp * 0.25f), 0, 1), end = attack.WindUp + (attack.Seconds - attack.WindUp) * 0.35f;
            float share = _time < attack.WindUp ? rise * rise : Math.Clamp(1 - (_time - end) / (attack.Seconds * 0.2f), 0, 1);
            var at = _time < attack.WindUp ? Struck(attack) : _spot;
            arm = (reaching, at + new Vector3(0, 0.3f, 0), share);
        }
        Pose.Update(seconds, _velocity.Length(), Place, Root, Facing, _legs, arm);
        var back = Quaternion.Inverse(Facing);
        int n = 0;
        foreach (var part in Kind.Body)
        {
            if (!part.Hull) continue;
            var shape = Pose.Around(part.Part, part.From, part.To, part.Radius, Place);
            _hull[n++] = shape with { From = Vector3.Transform(shape.From - Root, back), To = Vector3.Transform(shape.To - Root, back) };
        }
    }

    /// <summary>Moves it with everything that belongs to it, across the border of a world that wraps around.</summary>
    public void Shift(Vector3 offset)
    {
        (Place, PreviousPlace, Home, _spot, _wander) = (Place + offset, PreviousPlace + offset, Home + offset, _spot + offset, _wander + offset);
        foreach (var leg in _legs) leg.Shift(offset);
    }

    public SavedGiant ToSaved() => new(Kind.Name, Place.X, Place.Y, Place.Z, Yaw, Health, [.. _legs.Select(leg => leg.Health)]);

    /// <summary>Takes over how hurt it was.</summary>
    public void Restore(SavedGiant saved)
    {
        Health = Math.Clamp(saved.Health, 1, Kind.Health);
        for (int i = 0; i < _legs.Length && i < saved.Legs?.Length; i++) _legs[i].Health = MathF.Min(saved.Legs[i], Kind.LegHealth);
        // It was on its knees.
        if (Kind.KneelSeconds > 0) foreach (var leg in _legs) if (leg.Broken) leg.Health = Kind.LegHealth * 0.6f;
        PlantFeet();
    }

    private static void Ease(ref float value, float goal, float rate, float seconds) => value += (goal - value) * MathF.Min(1, rate * seconds);
    private static int Floor(float value) => (int)MathF.Floor(value);
}

/// <summary>A giant as it is saved with the world.</summary>
public sealed record SavedGiant(string Kind, float X, float Y, float Z, float Yaw, float Health, float[]? Legs);
