using System.Numerics;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.PhysicsSystem;

namespace EdwinCraft.Core.Characters;

/// <summary>What an NPC is doing, as shown by its animation. The numbers go over the network.</summary>
public enum NpcAction : byte { Idle = 0, Walk = 1, Run = 2, Fall = 3, Swim = 4, Talk = 5, Sleep = 6, Work = 7 }

/// <summary>
/// A non-player character with retro-game behaviour: stand around, pick a direction, stroll for a few seconds,
/// hop over what blocks the way, turn back at water and stay near home. Physics is the player's
/// <see cref="PlayerBody"/>, so NPCs climb one-block ledges, fall and swim like the player.
/// </summary>
public sealed class Npc : Entity
{
    /// <summary>Default stroll distance from where an NPC appeared; a kind can set its own (<see cref="NpcTraits.HomeRadius"/>).</summary>
    public const float HomeRadius = 10f;
    /// <summary>Turning speed in radians per second.</summary>
    public const float TurnRate = 5f;
    public const float MinIdleSeconds = 1.5f, MaxIdleSeconds = 5f;
    public const float MinWalkSeconds = 1.5f, MaxWalkSeconds = 4.5f;

    private readonly Random _random;
    private readonly Func<int, int, int, bool> _isSolid, _isFluid;
    private float _stateLeft;
    private float _heading;
    private float _airSeconds;
    private float _blockedSeconds;
    private readonly VoiceTimer _voice;

    /// <summary>Hits an NPC takes before it is knocked out, how long it lies there and how long it runs away after a hit.</summary>
    public const int MaxHealth = 5;
    public const float KnockedOutSeconds = 5f, FleeSeconds = 3.5f, FleeSpeedFactor = 1.7f;
    /// <summary>Horizontal speed a hit gives (blocks per second), how fast it fades, and the upward speed.</summary>
    public const float KnockbackSpeed = 7f, KnockbackDecay = 7f, KnockbackLift = 5f;

    private Vector2 _push;
    private float _flee, _knockedOut;

    /// <summary>Hits left before the NPC is knocked out; refills while it lies on the ground.</summary>
    public override int Health => _health;
    private int _health = MaxHealth;
    public override bool KnockedOut => _knockedOut > 0;

    public override bool Hit(Vector3 attacker, float damage)
    {
        if (KnockedOut) return false;
        var away = new Vector2(Body.Position.X - attacker.X, Body.Position.Z - attacker.Z);
        away = away.LengthSquared() > 1e-4f ? Vector2.Normalize(away) : new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw));
        _push = away * KnockbackSpeed;
        Body.Launch(KnockbackLift);
        HurtFlash = 1;
        (_greets, _greetsAgain, _recovers) = (0, GreetAgainSeconds, RecoverSeconds);
        (_lured, _fed) = (0, 0);
        WakeUp();
        _health -= Math.Max(1, (int)MathF.Round(damage));
        if (Health <= 0)
        {
            _knockedOut = KnockedOutSeconds;
            Walking = false;
            return true;
        }
        RunFrom(attacker);
        foreach (var mate in Herd)
            if (mate != this && !mate.KnockedOut && Vector3.Distance(mate.Body.Position, Body.Position) < AlarmDistance) mate.RunFrom(attacker);
        return true;
    }

    /// <summary>Runs away from <paramref name="threat"/> for <see cref="FleeSeconds"/>.</summary>
    private void RunFrom(Vector3 threat)
    {
        var away = new Vector2(Body.Position.X - threat.X, Body.Position.Z - threat.Z);
        _flee = _stateLeft = FleeSeconds;
        WakeUp();
        Walking = true;
        if (away.LengthSquared() > 1e-4f) _heading = CharacterAnimator.YawOf(away.X, away.Y);
    }

    /// <summary>A hit scares the herd members this near to the one that was hit.</summary>
    public const float AlarmDistance = 12f;

    /// <summary>The animals it appeared with, itself included; empty for loners.</summary>
    public IReadOnlyList<Npc> Herd { get; internal set; } = [];

    /// <summary>The house it lives in; null for those who wander the land.</summary>
    public Residence? House { get; internal set; }
    /// <summary>Stroll distance instead of the kind's own.</summary>
    internal float? HomeRadiusOverride { get; set; }
    /// <summary>Whether someone with a house goes inside now (night, rain) instead of strolling in front of it.</summary>
    public bool SeeksShelter { get; internal set; }
    /// <summary>Whether it has arrived behind its door.</summary>
    public bool Indoors { get; internal set; }
    // Without a known way in or out it first goes to the spot before the door, so that the straight line leads through it.
    private bool _atDoor;
    private float _detour;

    // On the way to a place: the points still to walk to, or the search for them.
    private Vector3 _goal;
    private WaySearch? _search;
    private IReadOnlyList<Vector3>? _way;
    private int _wayAt;
    private float _nearest;
    private int _stops;
    // Seconds it heads straight for the place because no way was found.
    private float _noWay;

    /// <summary>People stop for a player this near and look at them, for a moment and not again right away.</summary>
    public const float GreetDistance = 3f, GreetSeconds = 4f, GreetAgainSeconds = 25f;
    /// <summary>Seconds until one of the hits it took is forgotten.</summary>
    public const float RecoverSeconds = 20f;
    private float _greets, _greetsAgain, _recovers;
    private Vector3 _greeted;

    /// <summary>Tells it that a player is near: it greets them when it has the time.</summary>
    internal void Notice(Vector3 player)
    {
        if (_greets > 0) _greeted = player;
        else if (_greetsAgain <= 0 && _flee <= 0 && !KnockedOut && Health == MaxHealth && Body.OnGround && (!SeeksShelter || Indoors))
            (_greets, _greetsAgain, _greeted) = (GreetSeconds, GreetAgainSeconds, player);
    }

    /// <summary>Animals see food in a player's hand this far off and come this near to it.</summary>
    public const float FoodDistance = 9f, BegDistance = 1.8f;
    /// <summary>A player this near wakes an animal.</summary>
    public const float WakeDistance = 2.5f;
    /// <summary>How long an animal goes on following whoever fed it.</summary>
    public const float FedSeconds = 60f;
    /// <summary>How long it eats and takes nothing else, so that several clicks do not waste food.</summary>
    public const float ChewSeconds = 8f;
    private const float MinDrowsySeconds = 2f, MaxDrowsySeconds = 25f;
    private float _lured, _fed, _drowsy;
    private Vector3 _food;

    /// <summary>Whether it is time to sleep and nobody disturbs it.</summary>
    internal bool Rests { get; set; }
    /// <summary>Whether it lies asleep.</summary>
    public bool IsAsleep { get; private set; }

    // It takes a while until it falls asleep, and the others of its herd do so at other times.
    private void WakeUp() => (IsAsleep, _drowsy) = (false, Between(MinDrowsySeconds, MaxDrowsySeconds));

    /// <summary>Shows it food at a player's feet; it comes while this goes on, and after being fed also without.</summary>
    internal void Lure(Vector3 player) => (_lured, _food) = (0.25f, player);

    /// <summary>Whether it was fed not long ago and follows also without food.</summary>
    public bool IsFed => _fed > 0;

    /// <summary>Whether someone ever fed it: it stays in the world, near where it was led (<see cref="NpcPopulation.Tame"/>).</summary>
    public bool IsTame { get; internal set; }
    private const float TameRadius = 5f;

    /// <summary>Seconds a young one has lived.</summary>
    public float Age { get; internal set; }
    /// <summary>The part of its youth that a meal saves a young one.</summary>
    public const float MealGrowth = 0.1f;
    /// <summary>How long an animal that had young has no more, and how near two of them must be.</summary>
    public const float FamilyRestSeconds = 300f, MateDistance = 4f;
    private float _familyRest;

    /// <summary>Whether it would have young with another one like it: grown up, just fed and without young of late.</summary>
    internal bool WantsYoung => Animator.Model.Young != null && IsFed && _familyRest <= 0 && !KnockedOut;
    internal void HadYoung() => _familyRest = FamilyRestSeconds;

    /// <summary>Goes on as the grown-up that <paramref name="young"/> has become.</summary>
    internal void GrewFrom(Npc young)
    {
        (Yaw, _heading, Home, IsTame, _fed) = (young.Yaw, young.Yaw, young.Home, young.IsTame, young._fed);
        _familyRest = FamilyRestSeconds;
        if (young.Herd.Count == 0) return;
        Herd = [.. young.Herd.Select(n => n == young ? this : n)];
        foreach (var mate in Herd) mate.Herd = Herd;
    }

    /// <summary>Gives it food: it is well again and stays with the player for a while. False when it cannot eat now.</summary>
    public bool Feed()
    {
        if (!Animator.Model.Npc.Animal || KnockedOut || _flee > 0 || _fed > FedSeconds - ChewSeconds) return false;
        WakeUp();
        _health = MaxHealth;
        _fed = FedSeconds;
        IsTame = true;
        ProductIn ??= Animator.Model.Npc.Product?.Seconds;
        if (Animator.Model.Grown?.Npc.Young is { } youth) Age += youth.GrowSeconds * MealGrowth;
        return true;
    }

    /// <summary>Seconds until it has something to give (<see cref="NpcTraits.Product"/>), 0 when it has; null until it is fed again.</summary>
    public float? ProductIn { get; internal set; }

    /// <summary>Whether it has something to give and is calm enough for that.</summary>
    public bool HasProduct => ProductIn <= 0 && !KnockedOut && _flee <= 0;

    /// <summary>Takes what it has to give; false when there is nothing now.</summary>
    public bool TakeProduct()
    {
        if (!HasProduct) return false;
        ProductIn = null;
        return true;
    }

    // Overrides the stroll of an animal that sleeps or smells food.
    private void FollowNeeds(float seconds)
    {
        _lured = Math.Max(0, _lured - seconds);
        _fed = Math.Max(0, _fed - seconds);
        if (_lured > 0 && _flee <= 0)
        {
            WakeUp();
            // A tame one stays where it was led to.
            if (IsTame) Home = Body.Position;
            _detour = Math.Max(0, _detour - seconds);
            Walking = FlatDistance(_food) > BegDistance;
            _stateLeft = Math.Max(_stateLeft, 0.5f);
            if (_detour <= 0 || !Walking) Face(_food);
            return;
        }
        if (!Rests || _flee > 0 || !Body.OnGround)
        {
            if (IsAsleep || _flee > 0) WakeUp();
            return;
        }
        _drowsy = Math.Max(0, _drowsy - seconds);
        IsAsleep = _drowsy <= 0;
        if (!IsAsleep) return;
        Walking = false;
        _heading = Yaw;
        _stateLeft = Math.Max(_stateLeft, 0.5f);
    }

    /// <summary>Seconds it works on one plant, and on one spot elsewhere.</summary>
    public const float WorkSeconds = 3f, LongWorkSeconds = 9f;
    private WorkTask? _task;
    private float _workLeft;

    /// <summary>What it goes to or works on (<see cref="VillageLife"/>).</summary>
    public WorkTask? Task
    {
        get => _task;
        internal set => (_task, _workLeft, IsWorking, WorkDone) = (value, value?.Seconds ?? 0, false, false);
    }
    /// <summary>What it does in the morning; null for those who stay at home or visit someone.</summary>
    public Occupation? Occupation { get; internal set; }
    /// <summary>The tool in its hand, on the way to its work, too.</summary>
    public override ushort Held => Journey is { } travel ? KnockedOut ? (ushort)0 : travel.Carries : SeeksShelter || _flee > 0 || KnockedOut ? (ushort)0 : _task?.Tool ?? 0;

    /// <summary>What it walks along a road with, and where it is to be; null for those who do not travel.</summary>
    public Travel? Journey { get; internal set; }

    // The spot moves on by itself, always a little ahead: who falls behind hurries, who is too fast slows down.
    private void KeepUp(in Travel travel)
    {
        float behind = FlatDistance(travel.Spot);
        _pace = travel.Speed * Math.Clamp(behind / Travel.Lead, 0, HurryFactor);
        Walking = behind > 0.4f;
        // The road is dry, also where it crosses water, and the stroll must not begin on it.
        _walksWay = true;
        _stateLeft = Math.Max(_stateLeft, 0.5f);
        if (Walking) Face(travel.Spot);
    }

    private const float HurryFactor = 2.2f;
    // Blocks per second instead of its usual ones.
    private float? _pace;

    /// <summary>Whether it stands at its work.</summary>
    public bool IsWorking { get; private set; }
    /// <summary>Whether it is done with that and may get another.</summary>
    internal bool WorkDone { get; private set; }
    /// <summary>Whether there was no way to its work; it does not try again on that day.</summary>
    internal bool CannotWork { get; private set; }
    internal void StopWork()
    {
        Task = null;
        CannotWork = false;
    }

    private void DoWork(in WorkTask task, float seconds)
    {
        if (IsWorking && FlatDistance(task.Spot) > 1) IsWorking = false;
        if (!IsWorking)
        {
            if (_goal != task.Spot) _noWay = 0;
            IsWorking = WalkTo(task.Spot, comesBack: true);
            if (_noWay > 0)
            {
                Task = null;
                (CannotWork, _noWay) = (true, 0);
                return;
            }
        }
        if (!IsWorking) return;
        Walking = false;
        Face(task.Target);
        // It stops while it greets someone.
        if (_greets <= 0) WorkDone |= (_workLeft -= seconds) <= 0;
    }

    /// <summary>Its place among people who meet, by day (<see cref="VillageLife"/>); null while it is at home.</summary>
    public Meeting? Meeting { get; internal set; }
    /// <summary>Whether it stands at that place.</summary>
    public bool IsMeeting { get; private set; }
    /// <summary>Whether it is its turn to talk there.</summary>
    internal bool Talks { get; set; }
    // A meeting there is no way to; it does not try again.
    private Meeting? _missed;
    private bool _goesHome;

    /// <summary>What it strolls around: where it appeared, or its herd's first member did.</summary>
    public Vector3 Home { get; internal set; }
    public bool Walking { get; private set; }
    /// <summary>Velocity that moves it out of characters it overlaps, see <see cref="Crowding"/>.</summary>
    public Vector2 Crowd { get; internal set; }
    /// <summary>Horizontal speed reached in the last update, in blocks per second.</summary>
    public float Speed { get; private set; }

    public Npc(CharacterModel model, Vector3 feet, Func<int, int, int, bool> isSolid, Func<int, int, int, bool> isFluid, Random random,
        Func<int, int, int, Blocks.BlockShape>? shapeAt = null)
        : base(model, feet, isSolid, isFluid, shapeAt)
    {
        _random = random;
        _isSolid = isSolid;
        _isFluid = isFluid;
        Home = feet;
        Yaw = _heading = (float)(random.NextDouble() * MathF.Tau);
        _stateLeft = Between(MinIdleSeconds, MaxIdleSeconds);
        _voice = new VoiceTimer(random);
        WakeUp();
    }

    public override bool TakeVoiceCue(float seconds, Vector3 listener) => !IsAsleep && _voice.Take(seconds, Body.Position, listener);

    /// <summary>Advances the NPC by one step (same as <see cref="Entity.Tick"/>).</summary>
    public void Update(float seconds) => Tick(seconds);

    protected override void Simulate(float seconds)
    {
        HurtFlash = Math.Max(0, HurtFlash - seconds * 3);
        if (ProductIn is { } left) ProductIn = Math.Max(0, left - seconds);
        _push *= MathF.Exp(-KnockbackDecay * seconds);
        if (_knockedOut > 0)
        {
            // Lying on the back; gets up again with full health and runs off.
            _knockedOut -= seconds;
            Lying = Math.Min(1, Lying + seconds * 4);
            Body.Step(seconds, _push, false);
            Speed = 0;
            Action = NpcAction.Idle;
            Play(Animator, Action);
            Animator.Update(seconds, 0);
            if (_knockedOut <= 0)
            {
                _health = MaxHealth;
                _flee = FleeSeconds;
                Walking = true;
                _stateLeft = FleeSeconds;
            }
            return;
        }
        Lying = Math.Max(0, Lying - seconds * 3);
        _flee = Math.Max(0, _flee - seconds);
        _noWay = Math.Max(0, _noWay - seconds);
        _greets = Math.Max(0, _greets - seconds);
        _familyRest = Math.Max(0, _familyRest - seconds);
        if (Animator.Model.Grown != null) Age += seconds;
        _greetsAgain = Math.Max(0, _greetsAgain - seconds);
        if (_health < MaxHealth && (_recovers -= seconds) <= 0) (_health, _recovers) = (_health + 1, RecoverSeconds);
        _stateLeft -= seconds;
        if (_stateLeft <= 0)
        {
            Walking = !Walking;
            _stateLeft = Walking ? Between(MinWalkSeconds, MaxWalkSeconds) : Between(MinIdleSeconds, MaxIdleSeconds);
            if (Walking) _heading = PickHeading();
        }

        _walksWay = false;
        _pace = null;
        if (Journey is { } travel && _flee <= 0) KeepUp(travel);
        if (Meeting == null || SeeksShelter || _flee > 0) IsMeeting = false;
        if (House is { } house && _flee <= 0) FollowHouse(house, seconds);
        if (Animator.Model.Npc.Animal) FollowNeeds(seconds);
        if (_greets > 0)
        {
            Walking = _walksWay = false;
            Face(_greeted);
        }

        Yaw = AngleDifference(0, TurnToward(Yaw, _heading, TurnRate * seconds));
        var forward = new Vector2(MathF.Sin(Yaw), MathF.Cos(Yaw));
        bool jump = false;
        if (Walking)
        {
            var feet = Body.Position;
            var ahead = feet + new Vector3(forward.X, 0, forward.Y) * 0.8f;
            // Stay on land: turn around before stepping into water (unless already swimming). A way that was searched for is dry.
            bool facingHeading = !_walksWay && MathF.Abs(AngleDifference(Yaw, _heading)) < 1.2f;
            if (facingHeading && !Body.InFluid && (_isFluid(Floor(ahead.X), Floor(feet.Y), Floor(ahead.Z)) || _isFluid(Floor(ahead.X), Floor(feet.Y) - 1, Floor(ahead.Z))))
                _heading = AngleDifference(0, Yaw + MathF.PI);
            // Someone with a house stays where it finds the way back.
            else if (facingHeading && House is { } home && Body.OnGround && _flee <= 0 && LeadsAstray(home, Floor(ahead.X), Floor(feet.Y + 0.01f), Floor(ahead.Z)))
            {
                _heading = AngleDifference(0, Yaw + MathF.PI + Between(-0.8f, 0.8f));
                _detour = DetourSeconds;
            }
            // A neighbour in the way is no ledge to hop onto.
            jump = Body.InFluid || _blockedSeconds > 0.3f && Crowd == Vector2.Zero;
        }

        var before = Body.Position;
        float speed = Walking && MathF.Abs(AngleDifference(Yaw, _heading)) < 1.2f ? _pace ?? Animator.Model.WalkSpeed * (_flee > 0 ? FleeSpeedFactor : 1) : 0;
        // Nose or tail against a wall: the body's box is too short to hold them, so stop, and step away when they are in it.
        var size = Animator.Model.Body;
        bool noseBlocked = Blocked(forward, size.Front, 0.1f), tailBlocked = Blocked(-forward, size.Back, 0);
        float walk = noseBlocked ? 0 : speed;
        if (noseBlocked && !tailBlocked && Blocked(forward, size.Front, 0)) walk = -BackOffSpeed;
        else if (tailBlocked && !noseBlocked && speed == 0) walk = BackOffSpeed;
        Body.Step(seconds, forward * walk + _push + Crowd, jump && !noseBlocked);
        var moved = Body.Position - before;
        Speed = seconds > 0 ? new Vector2(moved.X, moved.Z).Length() / seconds : 0;

        // Walls that the step-up cannot climb: hop, and give up on this direction if that fails too.
        if (speed > 0 && Speed < speed * 0.3f) _blockedSeconds += seconds;
        else _blockedSeconds = 0;
        // Travellers know only their road: they go on hopping.
        if (_blockedSeconds > 1f && Journey == null)
        {
            _blockedSeconds = 0;
            // Something was built on the way: look for another one, but not again and again.
            if (_walksWay) DropWay(++_stops >= 3);
            else (_heading, _detour) = (PickHeading(), DetourSeconds);
        }

        _airSeconds = Body.OnGround || Body.InFluid ? 0 : _airSeconds + seconds;
        Action = Body.InFluid ? NpcAction.Swim : _airSeconds > 0.15f ? NpcAction.Fall
            : Speed <= 0.3f ? IsAsleep ? NpcAction.Sleep : _greets > 1.5f || Talks && IsMeeting ? NpcAction.Talk : IsWorking ? NpcAction.Work : NpcAction.Idle : _flee > 0 ? NpcAction.Run : NpcAction.Walk;
        Play(Animator, Action);
        Animator.Holding = Held != 0;
        Animator.Update(seconds, Speed);
    }

    /// <summary>What it does now, which decides its clip.</summary>
    public NpcAction Action { get; private set; }

    internal static void Play(CharacterAnimator animator, NpcAction action)
    {
        switch (action)
        {
            case NpcAction.Swim: animator.Play("swim", "walk", "idle"); break;
            case NpcAction.Fall: animator.Play("fall", "jump", "idle"); break;
            case NpcAction.Run: animator.Play("run", "walk", "idle"); break;
            case NpcAction.Sleep: animator.Play("sleep", "idle"); break;
            case NpcAction.Work: animator.Play("work", "idle"); break;
            case NpcAction.Talk: animator.Play("talk", "idle"); break;
            case NpcAction.Walk: animator.Play("walk", "idle"); break;
            default: animator.Play("idle"); break;
        }
    }

    /// <summary>How far above or below its door someone with a house strolls.</summary>
    private const int MaxClimb = 2;

    // Whether a step to this column falls two blocks or more, or leads further up or down the hill than it may go.
    private bool LeadsAstray(Residence house, int x, int feetY, int z)
    {
        int climbed = feetY - Floor(house.Door.Y);
        if (_isSolid(x, feetY, z)) return climbed >= MaxClimb;
        if (_isSolid(x, feetY - 1, z)) return false;
        return climbed <= -MaxClimb || !_isSolid(x, feetY - 2, z);
    }

    /// <summary>How long someone on the way home walks elsewhere after running into a wall.</summary>
    private const float DetourSeconds = 1.5f;

    // Overrides the stroll while it is on its way in or out, and keeps it standing inside.
    private void FollowHouse(Residence house, float seconds)
    {
        _detour = Math.Max(0, _detour - seconds);
        if (SeeksShelter)
        {
            if (Indoors)
            {
                // Pushed around or chased out: start again at the door.
                if (FlatDistance(house.Inside) < 2f)
                {
                    Walking = false;
                    _heading = CharacterAnimator.YawOf(house.Door.X - Body.Position.X, house.Door.Z - Body.Position.Z);
                    return;
                }
                Indoors = _atDoor = false;
            }
            if (_noWay <= 0)
            {
                _atDoor = false;
                Indoors = WalkTo(house.Inside);
            }
            else if (!_atDoor) _atDoor = WalkTo(house.Door);
            else if (WalkTo(house.Inside)) Indoors = true;
        }
        else if (Indoors)
        {
            _atDoor = false;
            if (WalkTo(house.Door)) Indoors = false;
        }
        else
        {
            _atDoor = false;
            if (Task is { } task) DoWork(task, seconds);
            else if (Meeting is { } meeting && meeting != _missed) Attend(meeting);
            else if (_goesHome || FlatDistance(house.Garden) > GardenDistance) _goesHome = !WalkTo(house.Garden);
        }
    }

    /// <summary>Farther from its garden than this, a resident with nothing to do elsewhere goes back.</summary>
    private const float GardenDistance = 12f;

    // Goes to its place in the circle and stands there, facing the others.
    private void Attend(Meeting meeting)
    {
        if (IsMeeting && FlatDistance(meeting.Spot) > 1) IsMeeting = false;
        if (!IsMeeting)
        {
            if (_goal != meeting.Spot) _noWay = 0;
            IsMeeting = WalkTo(meeting.Spot, comesBack: true);
            // Heading there in a straight line could end anywhere: rather stay at home.
            if (_noWay > 0) (_missed, _noWay) = (meeting, 0);
        }
        if (!IsMeeting) return;
        Walking = false;
        Face(meeting.Centre);
    }

    /// <summary>Places a search looks at per tick, seconds until the next search after one that failed, and the most blocks it climbs down at once.</summary>
    private const int SearchPlacesPerTick = 80;
    private const float NoWaySeconds = 8f;
    private const int MaxDrop = 3;
    // Whether this step follows a way that was searched for.
    private bool _walksWay;

    /// <summary>
    /// Goes to a place, around whatever is in between (<see cref="WaySearch"/>); true once it is there. When there is
    /// no way it heads straight for the place for a while.
    /// </summary>
    /// <param name="comesBack">Only a way that can also be walked back.</param>
    private bool WalkTo(Vector3 place, bool comesBack = false)
    {
        if (_goal != place)
        {
            DropWay(false);
            (_goal, _stops) = (place, 0);
        }
        if (FlatDistance(place) < 0.4f && (_noWay > 0 || MathF.Abs(place.Y - Body.Position.Y) < 1.5f))
        {
            DropWay(false);
            return true;
        }
        // The stroll must not end on the way.
        _stateLeft = Math.Max(_stateLeft, 0.5f);
        Walking = true;
        if (_noWay > 0)
        {
            if (_detour <= 0) Face(place);
            return false;
        }
        if (_way == null)
        {
            // In the air or in water there is no place to start from yet.
            if (_search == null && !Body.OnGround)
            {
                if (_detour <= 0) Face(place);
                return false;
            }
            _search ??= new WaySearch(Body.Position, place, _isSolid, _isFluid, Animator.Model.Body.Width / 2, comesBack ? 1 : MaxDrop);
            _search.Advance(SearchPlacesPerTick);
            Walking = false;
            if (!_search.Done) return false;
            if (_search.Way is not { } found)
            {
                DropWay(true);
                return false;
            }
            (_way, _wayAt, _nearest, _search) = (found, 0, float.MaxValue, null);
            Walking = true;
        }
        while (_wayAt < _way.Count - 1 && FlatDistance(_way[_wayAt]) < 0.2f) (_wayAt, _nearest) = (_wayAt + 1, float.MaxValue);
        float left = FlatDistance(_way[_wayAt]);
        _nearest = MathF.Min(_nearest, left);
        // Knocked or chased off the way.
        if (left > _nearest + 1.5f)
        {
            DropWay(false);
            return false;
        }
        _walksWay = true;
        Face(_way[_wayAt]);
        return false;
    }

    private void DropWay(bool giveUp)
    {
        (_way, _search) = (null, null);
        if (giveUp) (_noWay, _stops) = (NoWaySeconds, 0);
    }

    private void Face(Vector3 place) => _heading = CharacterAnimator.YawOf(place.X - Body.Position.X, place.Z - Body.Position.Z);

    private float FlatDistance(Vector3 place) => new Vector2(place.X - Body.Position.X, place.Z - Body.Position.Z).Length();

    /// <summary>How fast an NPC moves its nose or tail out of a wall, in blocks per second.</summary>
    public const float BackOffSpeed = 0.8f;

    // Whether a wall is where the nose (or tail) ends. Only for bodies longer than their box. A ledge the walk climbs is no
    // wall, but one stands in the way of an animal that lowers its head to graze.
    private bool Blocked(Vector2 direction, float reach, float margin)
    {
        var size = Animator.Model.Body;
        if (reach <= size.Width / 2) return false;
        var feet = Body.Position;
        int x = Floor(feet.X + direction.X * (reach + margin)), z = Floor(feet.Z + direction.Y * (reach + margin));
        bool Solid(float height) => _isSolid(x, Floor(feet.Y + height), z);
        float nose = size.Height * 0.85f;
        return Solid(nose) && (nose > PlayerBody.StepHeight || Solid(PlayerBody.StepHeight + 0.05f))
            || !Walking && Solid(size.Height * 0.4f);
    }

    /// <summary>Random heading; beyond <see cref="HomeRadius"/> it points roughly back home.</summary>
    private float PickHeading()
    {
        var toHome = Home - Body.Position;
        float wander = (float)(_random.NextDouble() * MathF.Tau);
        if (new Vector2(toHome.X, toHome.Z).Length() > (HomeRadiusOverride ?? (IsTame ? TameRadius : Animator.Model.Npc.HomeRadius)))
            return CharacterAnimator.YawOf(toHome.X, toHome.Z) + (float)(_random.NextDouble() - 0.5);
        return wander;
    }

    private float Between(float min, float max) => min + (float)_random.NextDouble() * (max - min);

    private static int Floor(float v) => (int)MathF.Floor(v);

    /// <summary>Signed smallest angle from <paramref name="from"/> to <paramref name="to"/>, in (-pi, pi].</summary>
    public static float AngleDifference(float from, float to)
    {
        float d = (to - from) % MathF.Tau;
        if (d > MathF.PI) d -= MathF.Tau;
        if (d <= -MathF.PI) d += MathF.Tau;
        return d;
    }

    /// <summary>Turns <paramref name="from"/> toward <paramref name="to"/> by at most <paramref name="maxStep"/> radians.</summary>
    public static float TurnToward(float from, float to, float maxStep)
    {
        float d = AngleDifference(from, to);
        return from + Math.Clamp(d, -maxStep, maxStep);
    }
}
