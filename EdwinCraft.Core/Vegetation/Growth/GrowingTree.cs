using System.Numerics;

namespace EdwinCraft.Core.Vegetation.Growth;

public enum GrowthEventKind : byte
{
    /// <summary>The branch with key <see cref="GrowthEvent.Branch"/> (<see cref="TreeBranch.Key"/>) was cut, or for key 0 the trunk, <see cref="GrowthEvent.Height"/> blocks above the ground.</summary>
    Cut = 0,
    /// <summary>From now on something solid is <see cref="GrowthEvent.Height"/> blocks above the ground, and nothing grows past it; 0 for open sky.</summary>
    Roof = 1,
    /// <summary>The whole tree died. It stays bare and loses its twigs, then its thicker wood.</summary>
    Death = 2,
}

/// <summary>Something that happened to a tree after <paramref name="Season"/> seasons.</summary>
public readonly record struct GrowthEvent(int Season, uint Branch, float Height = 0, GrowthEventKind Kind = GrowthEventKind.Cut);

/// <summary>
/// One tree that grows season by season from local rules, instead of being drawn from a plan: leaves shade what is below
/// them, buds share the strength the crown gathers, wood grows rings, branches in the dark die, and buds that slept wake
/// up below a wound. So lost branches grow back and a stump sends up new stems without a rule of their own. The method
/// follows Palubicki et al., "Self-organizing tree models for image synthesis" (2009).
/// <para>
/// The same species, seed, <paramref name="crowding"/>, seasons and events give the same tree on every machine
/// (<see cref="SteadyMath"/>), so none of the shape has to be saved or sent.
/// </para>
/// </summary>
/// <param name="crowding">0 for a tree in the open to 1 in a dense wood, where light comes only from above and the trunk grows tall and bare.</param>
public sealed class GrowingTree(TreeSpecies species, uint seed, float crowding = 0)
{
    // The piece of wood between two buds. Parents always come before their children in the list.
    private struct Shoot
    {
        public int Parent;
        /// <summary>The next shoot of the same branch, or -1.</summary>
        public int Next;
        /// <summary>First branch growing from this shoot; the others follow through <see cref="Sibling"/>.</summary>
        public int Side, Sibling;
        /// <summary>First shoot of the branch this one belongs to.</summary>
        public int Branch;
        public uint Key;
        public Vector3 End, Direction;
        public int Born;
        /// <summary>Season its leaves are from.</summary>
        public int Leafed;
        /// <summary>Season it died in; -1 while it lives.</summary>
        public int Died;
        /// <summary>0 for the trunk, 1 for its branches, and so on.</summary>
        public byte Order;
        public byte BudsLeft;
        /// <summary>A bud or branch was lost here: the end no longer grows on.</summary>
        public bool Blunt;
        /// <summary>Near a wound: its buds wake up.</summary>
        public bool Woken;
        /// <summary>Its new shoots are stems of their own, not branches.</summary>
        public bool Stump;
        public bool Gone;
        public float Wood, FromTrunk;
        // Worked out anew each season: light for new growth, light of all leaves above, shoots above, strength.
        public float Demand, Light, Strength;
        public int Size;

        public readonly bool Lives => !Gone && Died < 0;
    }

    /// <summary>Most shoots a tree can have, whatever its rules say.</summary>
    public const int MaxShoots = 20_000;
    private const float SideBudShare = 0.9f, Luck = 0.7f, TipLuck = 0.6f, WoundVigour = 3, LightForLeaves = 0.3f;
    private const int WakesBelowWound = 4;

    private readonly GrowthRules _rules = species.Growth ?? throw new ArgumentException($"{species.Name} has no growth rules", nameof(species));
    private readonly ShadeGrid _shade = new((species.Growth?.ShootLength ?? 1) * 0.95f);
    private readonly float _limit = species.Height * (1 + new TreeRandom(seed).Signed() * species.SizeVariation);
    private Shoot[] _shoots = new Shoot[256];
    private int _count;
    private float _top, _roof = float.PositiveInfinity;

    public TreeSpecies Species => species;
    /// <summary>Seasons grown so far.</summary>
    public int Season { get; private set; }
    /// <summary>Pieces of wood it is made of, dead ones included.</summary>
    public int ShootCount { get; private set; }
    /// <summary>Height of its highest living shoot.</summary>
    public float Height { get; private set; }
    /// <summary>Trunk radius just above the ground, in blocks.</summary>
    public float TrunkRadius => _count == 0 || _shoots[0].Gone ? 0 : Radius(0);

    /// <summary>The tree after <paramref name="seasons"/>, with everything that happened to it on the way, in that order.</summary>
    public static GrowingTree After(TreeSpecies species, uint seed, int seasons, IEnumerable<GrowthEvent>? events = null, float crowding = 0)
    {
        var tree = new GrowingTree(species, seed, crowding);
        foreach (var e in events ?? [])
        {
            if (e.Season > seasons) continue;
            tree.GrowTo(e.Season);
            tree.Apply(e);
        }
        tree.GrowTo(seasons);
        return tree;
    }

    public void GrowTo(int season)
    {
        while (Season < season) GrowSeason();
    }

    public void GrowSeason()
    {
        if (Season == 0) Sow();
        Season++;
        DropGone();
        CastShade();
        GatherLight();
        AddWoodAndShed();
        ShareStrength();
        Measure();
    }

    private void Sow()
    {
        Add(-1, new Vector3(0, 0.05f, 0), Vector3.UnitY, 0, 0, startsBranch: true);
        Measure();
    }

    private int Add(int parent, Vector3 end, Vector3 direction, uint key, int order, bool startsBranch)
    {
        if (_count == _shoots.Length) Array.Resize(ref _shoots, _count * 2);
        _shoots[_count] = new Shoot
        {
            Parent = parent, Next = -1, Side = -1, Sibling = -1, Branch = startsBranch ? _count : _shoots[parent].Branch, Key = key,
            End = end, Direction = direction, Born = Season, Leafed = Season, Died = -1, Order = (byte)order, BudsLeft = (byte)_rules.Buds, Wood = 5e-5f
        };
        return _count++;
    }

    // Closes the gaps of lost shoots once they are many. Their order stays, and with it everything a season does.
    private void DropGone()
    {
        if (_count - ShootCount < 100 || (_count - ShootCount) * 3 < _count) return;
        var moved = new int[_count];
        int kept = 0;
        for (int i = 0; i < _count; i++) moved[i] = _shoots[i].Gone ? -1 : kept++;
        // Links are read from the old places, so they are all changed before any shoot moves.
        for (int i = 0; i < _count; i++)
        {
            ref var s = ref _shoots[i];
            if (s.Gone) continue;
            s.Side = Moved(FirstKept(s.Side));
            s.Next = s.Next >= 0 ? moved[s.Next] : -1;
        }
        for (int i = 0; i < _count; i++)
        {
            ref var s = ref _shoots[i];
            if (s.Gone) continue;
            s.Sibling = Moved(FirstKept(s.Sibling));
            s.Parent = Moved(s.Parent);
            s.Branch = moved[s.Branch];
        }
        for (int i = 0; i < _count; i++) if (moved[i] >= 0) _shoots[moved[i]] = _shoots[i];
        _count = kept;

        int Moved(int i) => i < 0 ? -1 : moved[i];
        int FirstKept(int i)
        {
            while (i >= 0 && _shoots[i].Gone) i = _shoots[i].Sibling;
            return i;
        }
    }

    private bool Leafy(in Shoot s) => Season - s.Leafed <= _rules.LeafSeasons;

    private void CastShade()
    {
        float reach = 2, top = 2;
        for (int i = 0; i < _count; i++)
        {
            ref var s = ref _shoots[i];
            if (!s.Lives) continue;
            reach = MathF.Max(reach, MathF.Max(MathF.Abs(s.End.X), MathF.Abs(s.End.Z)));
            top = MathF.Max(top, s.End.Y);
        }
        _top = top;
        _shade.Clear(reach, top);
        for (int i = 0; i < _count; i++)
            if (_shoots[i].Lives && Leafy(_shoots[i])) _shade.Add(_shoots[i].End, _rules.Shade);
    }

    private float LightAt(Vector3 point)
    {
        // A shoot does not shade itself.
        float own = MathF.Max(0, _shade.At(point) - _rules.Shade);
        // Neighbours take the light from the sides, below their crowns.
        float neighbours = crowding * Math.Clamp((0.7f - point.Y / MathF.Max(3, _top)) * 2, 0, 0.7f);
        return Math.Clamp(1 - own - neighbours, 0.02f, 1);
    }

    // Side buds that may open this season: fresh ones, those near a wound, and now and then one that slept.
    private int OpenBuds(in Shoot s)
    {
        if (s.BudsLeft == 0 || s.Order >= _rules.Orders) return 0;
        bool open = s.Woken || s.Born >= Season - 1
            || s.End.Y > 0.25f * _top && Roll(s.Key, Season, 1) < _rules.Waking;
        return open ? s.BudsLeft : 0;
    }

    private bool NextLives(in Shoot s) => s.Next >= 0 && _shoots[s.Next].Lives;

    // From the tips down to the root.
    private void GatherLight()
    {
        for (int i = 0; i < _count; i++) (_shoots[i].Demand, _shoots[i].Light, _shoots[i].Size) = (0, 0, 0);
        for (int i = _count - 1; i >= 0; i--)
        {
            ref var s = ref _shoots[i];
            if (!s.Lives) continue;
            float light = LightAt(s.End);
            if (Leafy(s)) s.Light += light;
            s.Size++;
            if (!NextLives(s) && !s.Blunt) s.Demand += light;
            s.Demand += light * SideBudShare * OpenBuds(s);
            if (s.Parent < 0) continue;
            ref var parent = ref _shoots[s.Parent];
            parent.Demand += s.Demand;
            parent.Light += s.Light;
            parent.Size += s.Size;
        }
    }

    private void AddWoodAndShed()
    {
        for (int i = 0; i < _count; i++)
        {
            ref var s = ref _shoots[i];
            if (s.Gone) continue;
            if (s.Parent >= 0)
            {
                ref var parent = ref _shoots[s.Parent];
                if (parent.Gone) { s.Gone = true; continue; }
                if (s.Died < 0) s.Died = parent.Died;
            }
            if (s.Died >= 0)
            {
                // Thick dead wood stays on the tree longer than twigs.
                if (Season - s.Died > _rules.DeadSeasons * (0.3f + 12 * MathF.Sqrt(s.Wood))) s.Gone = true;
                continue;
            }
            s.Wood += s.Light * _rules.RingArea;
            if (s.Branch != i || i == 0 || s.Size <= 2) continue;
            int age = Season - s.Born;
            // Size to the power of 0.8, near enough, from square roots.
            float root = MathF.Sqrt(s.Size), needed = _rules.Shedding * root * MathF.Sqrt(root) * 1.1f;
            if (age > 3 && s.Light < needed || age > 5 && s.Order == 1 && s.End.Y < _rules.ClearTrunk * _top) s.Died = Season;
        }
    }

    // From the root back up to the buds, which grow with what reaches them.
    private void ShareStrength()
    {
        int grown = _count;
        _shoots[0].Strength = MathF.Min(_rules.Vigour * _shoots[0].Demand, _rules.Supply);
        float age = Math.Clamp(_top / _limit * 1.3f - 0.3f, 0, 1);
        float trunkLead = _rules.Lead + (_rules.LeadOld - _rules.Lead) * age;
        for (int i = 0; i < grown; i++)
        {
            var s = _shoots[i]; // A copy: new shoots may move the array.
            if (!s.Lives) continue;
            bool goesOn = NextLives(s);
            float light = LightAt(s.End);
            int buds = OpenBuds(s);
            float ahead = goesOn ? _shoots[s.Next].Demand : s.Blunt ? 0 : light;
            float aside = buds * light * SideBudShare;
            for (int k = s.Side; k >= 0; k = _shoots[k].Sibling) if (_shoots[k].Lives) aside += _shoots[k].Demand;
            float lead = s.Order == 0 ? trunkLead : _rules.LeadSide;
            float total = lead * ahead + (1 - lead) * aside;
            if (total <= 0) continue;
            float forward = s.Strength * lead * ahead / total, sideways = s.Strength - forward;

            if (goesOn) _shoots[s.Next].Strength = forward;
            else if (!s.Blunt) GrowOn(i, forward, light);
            if (aside <= 0) continue;
            for (int k = s.Side; k >= 0; k = _shoots[k].Sibling)
                if (_shoots[k].Lives) _shoots[k].Strength = sideways * _shoots[k].Demand / aside;
            float perBud = sideways * light * SideBudShare / aside * (s.Woken ? WoundVigour : 1);
            for (int k = 0; k < buds; k++)
                if (perBud + Roll(s.Key, Season, 2 + k) * Luck >= 1) Open(i, MathF.Max(1, perBud));
        }
    }

    private void GrowOn(int tip, float strength, float light)
    {
        var s = _shoots[tip];
        if (Extend(tip, s.Direction, strength, s.Key, s.Order, startsBranch: false) >= 0) return;
        // A tip that cannot grow on, because the tree is as big as it gets, still makes new leaves where it has light.
        if (light > LightForLeaves) _shoots[tip].Leafed = Season;
    }

    private void Open(int from, float strength)
    {
        var s = _shoots[from];
        int number = 0;
        for (int k = s.Side; k >= 0; k = _shoots[k].Sibling) number++;
        // The season is part of the key, so a branch that grows where one was cut is another branch.
        uint key = TreeRandom.Hash(s.Key ^ 0x9E3u, (uint)(Season * 16 + number));
        var random = new TreeRandom(seed ^ key);
        double around = (double)number / Math.Max(_rules.Buds, s.Stump ? _rules.StumpStems : 1) + s.Born * 0.381966 + s.Key % 7 * 0.159 + random.Signed() * 0.08;
        float angle = (s.Stump ? 12 : s.Order == 0 ? _rules.BranchAngle : _rules.TwigAngle) + random.Signed() * (s.Stump ? 6 : 14);
        int first = Extend(from, SteadyMath.Tilt(s.Direction, around, angle), strength, key, s.Stump ? 0 : s.Order + 1, startsBranch: true);
        if (first < 0) return;
        _shoots[first].Sibling = _shoots[from].Side;
        _shoots[from].Side = first;
        _shoots[from].BudsLeft--;
    }

    // Grows a row of shoots; returns the first, or -1 when the strength is not enough for one.
    private int Extend(int from, Vector3 direction, float strength, uint key, int order, bool startsBranch)
    {
        int shoots = Math.Min(_rules.ShootsPerSeason, (int)(strength + Roll(key, Season, 0) * TipLuck));
        if (shoots < 1 || _count + shoots > MaxShoots) return -1;
        // Near its greatest height and reach a tree grows less and less.
        float high = _shoots[from].End.Y / _limit;
        float vigour = Math.Clamp(1 - high * high * high, 0, 1);
        if (order > 0)
        {
            float far = _shoots[from].FromTrunk / (_rules.Reach * _limit);
            vigour *= Math.Clamp(1.1f - far * far, 0, 1);
        }
        if (vigour < 0.12f) return -1;
        float length = _rules.ShootLength * vigour * (order == 0 ? 1 : _rules.SideLength) * Math.Clamp(strength / shoots, 1, 1.4f);
        float wobble = order == 0 ? _rules.TrunkWobble : _rules.Wobble, up = order == 0 ? _rules.TrunkUpturn : _rules.Upturn;
        int at = from, first = -1;
        for (int k = 0; k < shoots; k++)
        {
            bool starts = startsBranch && k == 0;
            uint shootKey = starts ? key : TreeRandom.Hash(key, (uint)(Season * 8 + k) + 77);
            var random = new TreeRandom(seed ^ shootKey ^ 0x51ED27u);
            direction = SteadyMath.Tilt(direction, random.Float(), random.Float() * wobble);
            direction += _shade.Brighter(_shoots[at].End) * _rules.LightSeeking;
            direction.Y += up;
            // Branches turn up before they reach the ground.
            if (_shoots[at].End.Y + direction.Y * length < 0.4f) direction.Y = MathF.Max(direction.Y, 0.3f);
            // Under a roof the trunk stops, and branches go on sideways.
            if (_shoots[at].End.Y + direction.Y * length > _roof)
            {
                if (order == 0) return first;
                direction.Y = MathF.Min(direction.Y, 0);
            }
            direction = SteadyMath.Direction(direction);
            if (_shoots[at].End.Y + direction.Y * length > _roof) return first;
            var begin = _shoots[at].End;
            if (starts && _shoots[at].Stump)
            {
                // Stems come up around the edge of the stump, where the bark is.
                begin += SteadyMath.Direction(direction with { Y = 0 }) * (Radius(at) * 0.75f);
            }
            int next = Add(at, begin + direction * length, direction, shootKey, order, starts);
            _shoots[next].FromTrunk = order == 0 ? 0 : _shoots[at].FromTrunk + length;
            if (!starts) _shoots[at].Next = next;
            if (first < 0) first = next;
            at = next;
        }
        return first;
    }

    private float Roll(uint key, int season, int use) => new TreeRandom(((ulong)(seed ^ key) << 32) ^ (ulong)(season * 131 + use)).Float();

    /// <summary>Changes the tree now, whatever season the event names. False when it changes nothing, such as a cut on a branch the tree does not have.</summary>
    public bool Apply(GrowthEvent e)
    {
        switch (e.Kind)
        {
            case GrowthEventKind.Cut: return e.Branch == 0 ? Fell(e.Height) : CutBranch(e.Branch);
            case GrowthEventKind.Roof:
                _roof = e.Height > 0 ? e.Height : float.PositiveInfinity;
                return true;
            case GrowthEventKind.Death: return Die();
            default: return false;
        }
    }

    private bool Die()
    {
        if (_count == 0 || !_shoots[0].Lives) return false;
        for (int i = 0; i < _count; i++) if (_shoots[i].Lives) _shoots[i].Died = Season;
        Measure();
        return true;
    }

    private bool CutBranch(uint key)
    {
        int branch = -1;
        for (int i = 1; i < _count && branch < 0; i++)
            if (_shoots[i].Branch == i && _shoots[i].Key == key && !_shoots[i].Gone) branch = i;
        if (branch < 0) return false;
        Remove(branch);
        int below = _shoots[branch].Parent;
        for (int k = 0; k < WakesBelowWound && below >= 0; k++, below = _shoots[below].Parent)
        {
            ref var s = ref _shoots[below];
            if (!s.Lives) break;
            s.Woken = true;
            s.BudsLeft = Math.Max(s.BudsLeft, (byte)1);
        }
        Measure();
        return true;
    }

    // A stump is what is left of the first stem; it sends up new ones around its edge.
    private bool Fell(float height)
    {
        if (_count == 0) return false;
        int last = 0;
        while (_shoots[last].Next is >= 0 and var next && !_shoots[next].Gone && _shoots[next].End.Y <= height) last = next;
        if (_shoots[last].Next is >= 0 and var split && !_shoots[split].Gone)
        {
            // The cut goes through the next piece, whose lower end stays.
            float from = _shoots[last].End.Y, share = (height - from) / (_shoots[split].End.Y - from);
            if (share is > 0.05f and < 1)
            {
                _shoots[split].End = _shoots[last].End + (_shoots[split].End - _shoots[last].End) * share;
                last = split;
            }
        }
        for (int i = 1; i < _count; i++)
            if (_shoots[i].Branch != 0 || i > last) _shoots[i].Gone = true;
        ref var stump = ref _shoots[last];
        (stump.Next, stump.Side) = (-1, -1);
        for (int i = 0; i <= last; i++)
        {
            if (_shoots[i].Gone) continue;
            _shoots[i].Side = -1;
            _shoots[i].BudsLeft = 0;
        }
        stump.Blunt = true;
        stump.Stump = stump.Woken = true;
        stump.BudsLeft = (byte)_rules.StumpStems;
        if (_rules.StumpStems == 0)
            for (int i = 0; i <= last; i++) if (_shoots[i].Died < 0) _shoots[i].Died = Season;
        Measure();
        return true;
    }

    private void Remove(int shoot)
    {
        _shoots[shoot].Gone = true;
        for (int i = shoot + 1; i < _count; i++)
            if (_shoots[_shoots[i].Parent].Gone) _shoots[i].Gone = true;
    }

    private void Measure()
    {
        (ShootCount, Height) = (0, 0);
        for (int i = 0; i < _count; i++)
        {
            if (_shoots[i].Gone) continue;
            ShootCount++;
            if (_shoots[i].Died < 0) Height = MathF.Max(Height, _shoots[i].End.Y);
        }
    }

    private float Radius(int shoot) => MathF.Sqrt(_shoots[shoot].Wood / MathF.PI);

    /// <summary>A number that differs when any piece of wood does, for comparing trees between machines.</summary>
    public ulong Fingerprint()
    {
        ulong hash = 14695981039346656037;
        for (int i = 0; i < _count; i++)
        {
            ref var s = ref _shoots[i];
            if (s.Gone) continue;
            Mix(s.Key); Mix(Bits(s.End.X)); Mix(Bits(s.End.Y)); Mix(Bits(s.End.Z)); Mix(Bits(s.Wood)); Mix((uint)s.Died);
        }
        return hash;

        void Mix(uint value) => hash = (hash ^ value) * 1099511628211;
        static uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);
    }

    /// <summary>Twigs thinner than this share of the tree's height, with no more than two shoots, are left to the leaves they carry.</summary>
    private const float FinestTwig = 0.0009f;

    /// <summary>The shape as it stands now, for meshing and aiming like that of any other tree.</summary>
    /// <param name="picked">See <see cref="TreeSkeleton.Grow"/>.</param>
    public TreeSkeleton Skeleton(IReadOnlySet<uint>? picked = null)
    {
        var branches = new List<TreeBranch>();
        var leaves = new List<TreeLeaf>();
        float leafSize = _rules.LeafSize * Math.Clamp(0.22f + Height / 9f, 0.22f, 1f);
        // Leaves sit on the trunk only while it has hardly any branches.
        bool sapling = ShootCount < 60;
        if (_count > 0) AddBranch(0, -1);
        return TreeSkeleton.Of(species, Math.Min(TreeGrowth.MaxMaturity, (float)Season / _rules.Seasons), branches, leaves, picked);

        void AddBranch(int first, int parent)
        {
            ref var start = ref _shoots[first];
            int index = parent;
            bool stands = start.Parent < 0 || start.Size > 2 || !start.Lives || Radius(first) >= FinestTwig * Height;
            if (stands)
            {
                index = branches.Count;
                branches.Add(Wood(first, parent));
            }
            for (int i = first; i >= 0 && !_shoots[i].Gone; i = _shoots[i].Next)
            {
                ref var s = ref _shoots[i];
                if (s.Lives && Leafy(s) && (sapling || s.Order > 0))
                {
                    var random = new TreeRandom(s.Key ^ 0xA5A5u);
                    var beside = new Vector3(random.Signed(), random.Signed(), random.Signed()) * leafSize * 0.25f;
                    leaves.Add(new TreeLeaf(s.End + beside, Vector3.UnitY, leafSize * (0.8f + 0.4f * random.Float()), index, 1, random.Next()));
                }
                for (int k = s.Side; k >= 0; k = _shoots[k].Sibling) if (!_shoots[k].Gone) AddBranch(k, index);
            }
            if (stands) branches[index].LastDescendant = branches.Count - 1;
        }

        TreeBranch Wood(int first, int parent)
        {
            var points = new List<Vector3>();
            var radii = new List<float>();
            float foot = Radius(first);
            if (_shoots[first].Parent is >= 0 and var from)
            {
                points.Add(_shoots[from].Stump ? _shoots[first].End - _shoots[first].Direction * _rules.ShootLength : _shoots[from].End);
                radii.Add(MathF.Min(Radius(from), foot * 1.15f));
            }
            else
            {
                // Roots flare out where the trunk meets the ground.
                points.Add(Vector3.Zero);
                radii.Add(foot * 1.4f);
            }
            for (int i = first; i >= 0 && !_shoots[i].Gone; i = _shoots[i].Next)
            {
                // The flare takes as much height as the trunk is thick, whatever shoots are in it.
                if (parent < 0 && _shoots[i].End.Y < foot && _shoots[i].Next is >= 0 and var next && !_shoots[next].Gone) continue;
                points.Add(_shoots[i].End);
                radii.Add(MathF.Max(0.006f, Radius(i)));
            }
            float length = 0;
            for (int i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
            return new TreeBranch
            {
                Parent = parent, Level = Math.Min(2, (int)_shoots[first].Order), Key = _shoots[first].Key, Points = points.ToArray(),
                Radii = radii.ToArray(), Length = length, Dead = _shoots[first].Died >= 0
            };
        }
    }
}
