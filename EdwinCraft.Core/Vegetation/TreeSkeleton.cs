using System.Numerics;

namespace EdwinCraft.Core.Vegetation;

/// <summary>
/// How big a tree is at a growth stage. <c>maturity</c> is 0 for a fresh sapling, 1 for a full-grown tree and up to
/// <see cref="MaxMaturity"/> for old trees that are a little taller and much thicker. Height grows fast while young and
/// slows down later; the trunk thickens steadily (as real trees do: rings keep adding girth after height growth stops).
/// </summary>
public static class TreeGrowth
{
    public const float MaxMaturity = 1.6f;
    /// <summary>Height of a fresh sapling as a share of the full-grown height.</summary>
    public const float SaplingHeight = 0.025f;

    public static float HeightFactor(float maturity)
    {
        float m = Math.Clamp(maturity, 0, MaxMaturity);
        if (m <= 1) return SaplingHeight + (1 - SaplingHeight) * (1 - MathF.Pow(1 - m, 1.7f));
        return 1 + 0.12f * Math.Min(1, (m - 1) / 0.6f);
    }

    /// <summary>How grown a tree of a species is <paramref name="seconds"/> after it was planted. Old trees still thicken, but slowly.</summary>
    public static float MaturityAfter(TreeSpecies species, double seconds)
    {
        double grown = Math.Max(0, seconds) / (species.GrowMinutes * 60);
        return (float)Math.Min(MaxMaturity, grown <= 1 ? grown : 1 + (grown - 1) * OldGrowth);
    }

    /// <summary>Growth speed of a full-grown tree, as a share of a young one's.</summary>
    public const float OldGrowth = 0.25f;

    public static float RadiusFactor(float maturity)
    {
        float m = Math.Clamp(maturity, 0, MaxMaturity);
        if (m <= 1) return 0.03f + 0.97f * MathF.Pow(m, 1.15f);
        return 1 + 0.3f * Math.Min(1, (m - 1) / 0.6f);
    }

    /// <summary>Share (0..1) of the full-grown branch count present at <paramref name="maturity"/> between two thresholds.</summary>
    public static float Stage(float maturity, float from, float to)
    {
        float t = Math.Clamp((maturity - from) / (to - from), 0, 1);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>One branch (or the trunk) as a polyline with a radius per point, in tree space (the trunk base is the origin).</summary>
public sealed class TreeBranch
{
    /// <summary>Preorder index of the parent; -1 for the trunk.</summary>
    public int Parent { get; init; }
    /// <summary>0 trunk, 1 main branch or leader, 2 side branch.</summary>
    public int Level { get; init; }
    /// <summary>Stable id from the branch's place in the tree (parent key and child number), the same at every growth stage, so a cut branch stays cut while the tree grows.</summary>
    public uint Key { get; init; }
    public required Vector3[] Points { get; init; }
    public required float[] Radii { get; init; }
    /// <summary>Preorder index of this branch's last descendant (itself when it has none): the subtree is one index range.</summary>
    public int LastDescendant { get; internal set; }
    public float Length { get; init; }
    /// <summary>Dead wood that has not fallen yet; it carries no leaves.</summary>
    public bool Dead { get; init; }

    /// <summary>Wood volume of this branch alone (truncated cones), in cubic blocks.</summary>
    public float Volume
    {
        get
        {
            float v = 0;
            for (int i = 1; i < Points.Length; i++)
            {
                float a = Radii[i - 1], b = Radii[i];
                v += MathF.PI / 3 * Vector3.Distance(Points[i - 1], Points[i]) * (a * a + a * b + b * b);
            }
            return v;
        }
    }

    /// <summary>Point and radius at <paramref name="t"/> (0 base .. 1 tip) along the polyline, by length.</summary>
    public (Vector3 Point, float Radius, Vector3 Tangent) At(float t)
    {
        float target = Math.Clamp(t, 0, 1) * Length, walked = 0;
        for (int i = 1; i < Points.Length; i++)
        {
            float segment = Vector3.Distance(Points[i - 1], Points[i]);
            if (walked + segment >= target || i == Points.Length - 1)
            {
                float f = segment > 0 ? Math.Clamp((target - walked) / segment, 0, 1) : 0;
                var tangent = segment > 0 ? (Points[i] - Points[i - 1]) / segment : Vector3.UnitY;
                return (Vector3.Lerp(Points[i - 1], Points[i], f), Radii[i - 1] + (Radii[i] - Radii[i - 1]) * f, tangent);
            }
            walked += segment;
        }
        return (Points[0], Radii[0], Vector3.UnitY);
    }
}

/// <summary>One leaf card cluster: where it hangs, which way is out of the crown, its width and the branch holding it.</summary>
public readonly record struct TreeLeaf(Vector3 Center, Vector3 Outward, float Size, int Branch, float Shade, uint Hash);

/// <summary>
/// One fruit (or bunch): where it hangs and the branch holding it, which gives it away when it is cut.
/// <paramref name="Hash"/> is the same at every growth stage and names the fruit when it is picked.
/// </summary>
public readonly record struct TreeFruit(Vector3 Center, int Branch, uint Hash);

/// <summary>
/// The shape of one tree at one growth stage: trunk and branches as polylines, leaf card clusters and fruit. A pure function
/// of species, seed and maturity, so the same tree looks the same on every machine and at every distance, and a growing
/// tree keeps its shape (branch numbers, angles and bends come from per-branch random streams keyed by the branch's
/// place in the tree, not from a shared sequence). Meshing (<see cref="TreeMesher"/>) and aiming (<see cref="Raycast"/>)
/// both read it; far-terrain levels can use the same skeleton with a coarser mesh.
/// </summary>
public sealed class TreeSkeleton
{
    public required TreeSpecies Species { get; init; }
    public required float Maturity { get; init; }
    public List<TreeBranch> Branches { get; } = [];
    public List<TreeLeaf> Leaves { get; } = [];
    public List<TreeFruit> Fruits { get; } = [];
    public float Height { get; private set; }
    /// <summary>Bounding sphere in tree space, for quick ray rejection and culling.</summary>
    public Vector3 BoundsCenter { get; private set; }
    public float BoundsRadius { get; private set; }

    public TreeBranch Trunk => Branches[0];

    private const int TrunkSegments = 9, MainSegments = 5, TwigSegments = 3;
    private const float Deg = MathF.PI / 180f;

    /// <summary>
    /// Grows the skeleton of a tree. <paramref name="removed"/> holds keys of branches that were cut off: they and
    /// everything on them are left out (the trunk key 0 cannot be removed; a felled tree is gone as a whole).
    /// <paramref name="picked"/> holds the fruits (<see cref="TreeFruit.Hash"/>) that were picked.
    /// </summary>
    public static TreeSkeleton Grow(TreeSpecies species, uint seed, float maturity, IReadOnlySet<uint>? removed = null, IReadOnlySet<uint>? picked = null)
    {
        var tree = new TreeSkeleton { Species = species, Maturity = Math.Clamp(maturity, 0, TreeGrowth.MaxMaturity) };
        tree.Build(seed, removed);
        tree.AddFruits(picked);
        return tree;
    }

    /// <summary>A shape that was grown season by season (<see cref="Growth.GrowingTree"/>); branches come in preorder.</summary>
    internal static TreeSkeleton Of(TreeSpecies species, float maturity, List<TreeBranch> branches, List<TreeLeaf> leaves, IReadOnlySet<uint>? picked)
    {
        var tree = new TreeSkeleton { Species = species, Maturity = maturity };
        tree.Branches.AddRange(branches);
        tree.Leaves.AddRange(leaves);
        if (branches.Count == 0) return tree;
        tree.Height = branches.Max(b => b.Points.Max(p => p.Y));
        tree.Finish();
        tree.AddFruits(picked);
        return tree;
    }

    /// <summary>
    /// Only the trunk of the tree <see cref="Grow"/> would build (same shape, a fraction of the work): for trunk
    /// collision, which needs no branches.
    /// </summary>
    public static TreeSkeleton GrowTrunk(TreeSpecies species, uint seed, float maturity)
    {
        var tree = new TreeSkeleton { Species = species, Maturity = Math.Clamp(maturity, 0, TreeGrowth.MaxMaturity) };
        tree.Build(seed, null, trunkOnly: true);
        return tree;
    }

    /// <summary>Height of the tree <see cref="Grow"/> would build, without building it.</summary>
    public static float HeightOf(TreeSpecies species, uint seed, float maturity)
    {
        var rng = new TreeRandom(seed);
        return species.Height * (1 + rng.Signed() * species.SizeVariation) * TreeGrowth.HeightFactor(maturity);
    }

    private void Build(uint seed, IReadOnlySet<uint>? removed, bool trunkOnly = false)
    {
        var s = Species;
        float m = Maturity, grown = Math.Min(m, 1);
        var rng = new TreeRandom(seed);
        float size = 1 + rng.Signed() * s.SizeVariation;
        float height = s.Height * size * TreeGrowth.HeightFactor(m);
        float radius = MathF.Max(0.012f, s.TrunkRadius * size * TreeGrowth.RadiusFactor(m));
        bool broad = s.Form == TreeForm.Broadleaf;
        // Young broadleaf trees have one leader; the crown splits into several as the tree matures.
        float split = broad ? 1 + (s.LeaderStart - 1) * TreeGrowth.Stage(grown, 0.25f, 0.75f) : 1;
        Height = height;
        // Leaves shrink with small trees so a sapling is not a ball of full-size cards.
        float leafScale = Math.Clamp(0.22f + height / 9f, 0.22f, 1f);

        // Trunk: leans a little, wiggles, and is pulled back up (strongly for conifers: apical dominance).
        float leanAzimuth = rng.Float() * MathF.Tau;
        float lean = s.Lean * Deg * (0.3f + 0.7f * rng.Float());
        var dir = Tilt(Vector3.UnitY, leanAzimuth, lean);
        float trunkLength = height * split;
        var points = new Vector3[TrunkSegments + 2];
        var radii = new float[TrunkSegments + 2];
        float tipRadius = broad && split < 1 ? 0.62f : 0.06f;
        // A short first segment carries the root flare.
        float flare = Math.Min(0.35f, trunkLength * 0.08f);
        points[0] = Vector3.Zero;
        radii[0] = radius * 1.35f;
        points[1] = dir * flare;
        radii[1] = radius * 1.04f;
        float segment = (trunkLength - flare) / TrunkSegments;
        for (int i = 2; i < points.Length; i++)
        {
            var wobble = new TreeRandom(seed ^ 0x51ED27u ^ (uint)i * 2654435761u);
            dir = Vector3.Normalize(Wiggle(dir, ref wobble, s.Wobble * Deg * 0.6f) + Vector3.UnitY * (broad ? 0.35f : 0.8f));
            points[i] = points[i - 1] + dir * segment;
            float t = (float)(i - 1) / (points.Length - 2);
            radii[i] = MathF.Max(0.006f, radius * (1 - (1 - tipRadius) * t));
        }
        var trunk = new TreeBranch { Parent = -1, Level = 0, Key = 0, Points = points, Radii = radii, Length = PolylineLength(points) };
        Branches.Add(trunk);
        if (trunkOnly) { Finish(); return; }

        float mainLength = s.BranchLength * height;
        float crownTop = broad ? split : 0.97f;
        // Young trees keep branches low on the trunk; lower ones die off as the crown rises with age.
        float crownBase = MathF.Min(s.CrownBase, 0.06f) + (s.CrownBase - MathF.Min(s.CrownBase, 0.06f)) * (0.3f + 0.7f * TreeGrowth.Stage(grown, 0.2f, 1f));
        int mains = (int)MathF.Round(s.Branches * TreeGrowth.Stage(grown, 0.06f, 0.8f));
        for (int i = 0; i < mains; i++)
        {
            uint key = TreeRandom.Hash(0, (uint)i + 1);
            if (removed?.Contains(key) == true) continue;
            var r = new TreeRandom(seed ^ key);
            // Van der Corput spacing: a new branch fills the largest gap, older ones stay where they were.
            float u = crownBase + (crownTop - crownBase) * (0.04f + 0.94f * TreeRandom.VanDerCorput(i + 1));
            var (at, parentRadius, tangent) = trunk.At(u / split);
            float crown = (u - crownBase) / MathF.Max(0.05f, crownTop - crownBase);
            float profile = broad ? 0.55f + 0.45f * MathF.Sin(MathF.PI * Math.Clamp(0.15f + crown * 0.85f, 0, 1))
                                  : 0.08f + 0.92f * MathF.Pow(1 - crown, 0.9f);
            float length = mainLength * profile * (0.8f + 0.4f * r.Float());
            float azimuth = i * 2.39996f + r.Signed() * 0.35f;
            float angle = (s.BranchAngle + r.Signed() * s.BranchAngleVariation) * Deg;
            var start = Tilt(tangent, azimuth, angle);
            float r0 = MathF.Min(parentRadius * 0.72f, parentRadius * (0.3f + 0.5f * MathF.Sqrt(length / MathF.Max(0.01f, mainLength))));
            int index = AddBranch(0, 1, key, at, start, length, r0, s.BranchUpturn, r);
            AddTwigs(index, seed, grown, mainLength, leafScale, removed);
            Close(index);
        }

        if (broad && split < 1)
        {
            int leaders = 1 + (int)MathF.Round((s.Leaders - 1) * TreeGrowth.Stage(grown, 0.3f, 0.8f));
            var top = trunk.Points[^1];
            float rest = height - top.Y;
            for (int k = 0; k < leaders; k++)
            {
                uint key = TreeRandom.Hash(0, 100u + (uint)k);
                if (removed?.Contains(key) == true) continue;
                var r = new TreeRandom(seed ^ key);
                float azimuth = leanAzimuth + k * MathF.Tau / leaders + r.Signed() * 0.5f;
                float angle = (leaders == 1 ? 6 : 20 + 14 * r.Float()) * Deg;
                float length = rest / MathF.Cos(angle) * (0.85f + 0.2f * r.Float());
                float r0 = trunk.Radii[^1] * (leaders == 1 ? 0.95f : 0.82f / MathF.Sqrt(leaders) + 0.15f);
                int index = AddBranch(0, 1, key, top, Tilt(Vector3.UnitY, azimuth, angle), length, r0, 0.15f, r);
                AddTwigs(index, seed, grown, mainLength, leafScale, removed, 1.4f);
                Close(index);
            }
        }
        Close(0);

        AddLeaves(seed, leafScale, mains);
        Finish();
    }

    /// <summary>Side branches (level 2) along a main branch, each with its leaf clusters.</summary>
    private void AddTwigs(int parentIndex, uint seed, float grown, float mainLength, float leafScale, IReadOnlySet<uint>? removed, float countScale = 1)
    {
        var s = Species;
        var parent = Branches[parentIndex];
        float share = Math.Clamp(parent.Length / MathF.Max(0.01f, mainLength * 0.6f), 0.35f, 1.4f);
        int count = (int)MathF.Round(s.Twigs * countScale * share * TreeGrowth.Stage(grown, 0.15f, 0.9f));
        for (int j = 0; j < count; j++)
        {
            uint key = TreeRandom.Hash(parent.Key, (uint)j + 1);
            if (removed?.Contains(key) == true) continue;
            var r = new TreeRandom(seed ^ key);
            float u = 0.22f + 0.72f * TreeRandom.VanDerCorput(j + 1);
            var (at, parentRadius, tangent) = parent.At(u);
            float azimuth;
            if (s.Form == TreeForm.Conifer)
            {
                // Flat sprays: alternate left and right of the branch, in the horizontal plane.
                azimuth = (j % 2 == 0 ? 0.5f : -0.5f) * MathF.PI + r.Signed() * 0.25f;
            }
            else azimuth = j * 2.39996f + r.Signed() * 0.4f;
            float angle = (s.TwigAngle + r.Signed() * 12) * Deg;
            float length = parent.Length * s.TwigLength * (1 - 0.45f * u) * (0.75f + 0.5f * r.Float());
            var direction = s.Form == TreeForm.Conifer ? FlatTilt(tangent, azimuth, angle) : Tilt(tangent, azimuth, angle);
            int index = AddBranch(parentIndex, 2, key, at, direction, length, parentRadius * 0.55f, s.BranchUpturn * 0.6f, r, TwigSegments);
            Close(index);
        }
    }

    private int AddBranch(int parent, int level, uint key, Vector3 start, Vector3 direction, float length, float r0, float upturn, TreeRandom r, int segments = MainSegments)
    {
        var points = new Vector3[segments + 1];
        var radii = new float[segments + 1];
        points[0] = start;
        radii[0] = r0;
        var dir = direction;
        float step = length / segments;
        float wobble = Species.Wobble * Deg * 1.4f;
        for (int i = 1; i <= segments; i++)
        {
            dir = Vector3.Normalize(Wiggle(dir, ref r, wobble) + Vector3.UnitY * (upturn / segments));
            points[i] = points[i - 1] + dir * step;
            float t = (float)i / segments;
            radii[i] = MathF.Max(0.004f, r0 * (1 - 0.85f * t));
        }
        Branches.Add(new TreeBranch { Parent = parent, Level = level, Key = key, Points = points, Radii = radii, Length = length });
        return Branches.Count - 1;
    }

    private void Close(int index) => Branches[index].LastDescendant = Branches.Count - 1;

    private void AddLeaves(uint seed, float leafScale, int mains)
    {
        var s = Species;
        float card = s.LeafSize * leafScale;
        bool conifer = s.Form == TreeForm.Conifer;
        for (int b = 0; b < Branches.Count; b++)
        {
            var branch = Branches[b];
            bool hasTwigs = b + 1 < Branches.Count && Branches[b + 1].Parent == b;
            (float from, float spacing) = branch.Level switch
            {
                2 => (conifer ? 0.1f : 0.3f, 0.55f),
                1 => (conifer ? 0.12f : hasTwigs ? 0.6f : 0.25f, 0.6f),
                // The trunk carries leaves only while the tree has few branches (saplings, young conifer tips).
                _ => (mains < 3 ? 0.45f : s.Form == TreeForm.Conifer ? 0.9f : 2f, 0.45f)
            };
            if (from >= 1) continue;
            float leafy = branch.Length * (1 - from);
            int count = Math.Max(1, (int)MathF.Round(leafy * s.LeafDensity / (card * spacing)));
            if (branch.Level == 0) count = Math.Min(count, 6);
            var r = new TreeRandom(seed ^ branch.Key ^ 0xA5A5A5A5u);
            for (int k = 0; k < count; k++)
            {
                float t = from + (1 - from) * (count == 1 ? 1 : (k + 0.3f + 0.4f * r.Float()) / count);
                var (point, _, tangent) = branch.At(Math.Min(1, t));
                var jitter = new Vector3(r.Signed(), r.Signed() * 0.6f, r.Signed()) * card * 0.25f;
                float leafSize = card * (0.8f + 0.4f * r.Float()) * (branch.Level == 0 ? 0.8f : 1);
                Leaves.Add(new TreeLeaf(point + jitter + tangent * card * 0.1f, Vector3.UnitY, leafSize, b, 1, r.Next()));
            }
        }
    }

    /// <summary>Trees below this maturity bear no fruit.</summary>
    public const float FruitMaturity = 0.6f;

    // Some leaf clusters, always the same ones, have a fruit at their lower outer end, where the leaves do not hide it.
    private void AddFruits(IReadOnlySet<uint>? picked)
    {
        if (Species.Fruit == "" || Maturity < FruitMaturity) return;
        foreach (var leaf in Leaves)
        {
            var r = new TreeRandom(leaf.Hash ^ 0xF4017u);
            if (r.Float() * 100 >= Species.FruitPerHundredLeaves) continue;
            var fruit = new TreeFruit(leaf.Center + (leaf.Outward * 0.35f - Vector3.UnitY * 0.3f) * leaf.Size, leaf.Branch, r.Next());
            if (picked?.Contains(fruit.Hash) != true) Fruits.Add(fruit);
        }
    }

    // Crown shading and bounds once everything is placed: leaves low in the crown and near the trunk are darker
    // (they are shaded by the rest), and the cards face out of the crown for lighting.
    private void Finish()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var branch in Branches)
        foreach (var p in branch.Points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        if (Leaves.Count > 0)
        {
            var center = Vector3.Zero;
            float low = float.MaxValue, high = float.MinValue;
            foreach (var leaf in Leaves) { center += leaf.Center; low = MathF.Min(low, leaf.Center.Y); high = MathF.Max(high, leaf.Center.Y); }
            center /= Leaves.Count;
            float reach = 0.01f;
            foreach (var leaf in Leaves) reach = MathF.Max(reach, new Vector2(leaf.Center.X - center.X, leaf.Center.Z - center.Z).Length());
            for (int i = 0; i < Leaves.Count; i++)
            {
                var leaf = Leaves[i];
                var outward = leaf.Center - center + new Vector3(0, 0.35f * (high - low + 0.1f), 0);
                outward = outward.LengthSquared() > 1e-6f ? Vector3.Normalize(outward) : Vector3.UnitY;
                float up = high > low ? (leaf.Center.Y - low) / (high - low) : 1;
                float side = new Vector2(leaf.Center.X - center.X, leaf.Center.Z - center.Z).Length() / reach;
                float shade = 0.55f + 0.3f * up + 0.2f * side;
                Leaves[i] = leaf with { Outward = outward, Shade = MathF.Min(1.05f, shade) };
                var extent = new Vector3(leaf.Size * 0.5f);
                min = Vector3.Min(min, leaf.Center - extent);
                max = Vector3.Max(max, leaf.Center + extent);
            }
        }
        BoundsCenter = (min + max) / 2;
        BoundsRadius = (max - min).Length() / 2;
    }

    /// <summary>Wood volume of a branch and everything on it, and how many leaf clusters and fruits it carries.</summary>
    public (float Volume, int Leaves, int Fruits) Subtree(int branch)
    {
        var b = Branches[branch];
        float volume = 0;
        for (int i = branch; i <= b.LastDescendant; i++) volume += Branches[i].Volume;
        int leaves = 0;
        foreach (var leaf in Leaves) if (leaf.Branch >= branch && leaf.Branch <= b.LastDescendant) leaves++;
        int fruits = 0;
        foreach (var fruit in Fruits) if (fruit.Branch >= branch && fruit.Branch <= b.LastDescendant) fruits++;
        return (volume, leaves, fruits);
    }

    /// <summary>Most a thin twig or leaf counts as for aiming, so small parts are still easy to hit.</summary>
    public const float MinAimRadius = 0.12f;

    /// <summary>How far behind a branch the trunk may be hit and still win the aim (branch roots stick out of the bark).</summary>
    public const float TrunkPreference = 0.3f;

    /// <summary>
    /// Nearest part of the tree along a ray in tree space: a branch (as a capsule, at least <see cref="MinAimRadius"/>
    /// thick), a leaf cluster or a fruit (as spheres, counted as their branch). Returns the ray distance and branch index.
    /// </summary>
    public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, out float distance, out int branch)
    {
        distance = float.MaxValue;
        branch = -1;
        // Quick reject with the bounding sphere.
        var toCenter = BoundsCenter - origin;
        float along = Vector3.Dot(toCenter, direction);
        float closest = (toCenter - direction * along).LengthSquared();
        if (closest > BoundsRadius * BoundsRadius || along < -BoundsRadius || along - BoundsRadius > maxDistance) return false;
        float trunkDistance = float.MaxValue;
        for (int b = 0; b < Branches.Count; b++)
        {
            var points = Branches[b].Points;
            var radii = Branches[b].Radii;
            for (int i = 1; i < points.Length; i++)
            {
                float r = MathF.Max(MinAimRadius, MathF.Max(radii[i - 1], radii[i]));
                if (!RayCapsule(origin, direction, points[i - 1], points[i], r, out float t) || t > maxDistance) continue;
                if (b == 0) trunkDistance = MathF.Min(trunkDistance, t);
                if (t < distance)
                {
                    distance = t;
                    branch = b;
                }
            }
        }
        foreach (var leaf in Leaves)
        {
            float r = leaf.Size * 0.35f;
            var oc = leaf.Center - origin;
            float tc = Vector3.Dot(oc, direction);
            float d2 = oc.LengthSquared() - tc * tc;
            if (d2 > r * r) continue;
            float t = tc - MathF.Sqrt(r * r - d2);
            if (t < 0) t = 0;
            if (t < distance && t <= maxDistance) { distance = t; branch = leaf.Branch; }
        }
        if (FruitAlong(origin, direction, MathF.Min(distance, maxDistance), out float fruitDistance) is { } hanging)
        {
            distance = fruitDistance;
            branch = hanging.Branch;
        }
        // Branches start on the trunk axis, so their roots poke out of the bark, and leaf clusters near the trunk
        // round out over it: a ray at the trunk then reports the branch. When the trunk is hit just behind, the
        // player was aiming at the trunk.
        if (branch > 0 && trunkDistance - distance < TrunkPreference) { branch = 0; distance = trunkDistance; }
        return branch >= 0;
    }

    /// <summary>Smallest radius a fruit has for picking, so a hand does not have to aim to the centimetre.</summary>
    public const float MinFruitRadius = 0.16f;

    /// <summary>The nearest fruit along a ray in tree space, also between leaves; null when the ray passes them all.</summary>
    public TreeFruit? FruitAlong(Vector3 origin, Vector3 direction, float maxDistance, out float distance)
    {
        // A bunch reaches about one piece further than a single fruit.
        float r = MathF.Max(MinFruitRadius, Species.FruitSize * (Species.FruitPieces > 1 ? 1.5f : 0.6f));
        TreeFruit? best = null;
        distance = maxDistance;
        foreach (var fruit in Fruits)
        {
            var to = fruit.Center - origin;
            float along = Vector3.Dot(to, direction);
            if (along < 0 || along > distance || to.LengthSquared() - along * along > r * r) continue;
            distance = along;
            best = fruit;
        }
        return best;
    }

    // Ray against a capsule: closest approach of the ray to the segment, backed off to the surface.
    private static bool RayCapsule(Vector3 o, Vector3 d, Vector3 a, Vector3 b, float r, out float t)
    {
        t = 0;
        var ab = b - a;
        var ao = o - a;
        float abab = Vector3.Dot(ab, ab), abd = Vector3.Dot(ab, d), abao = Vector3.Dot(ab, ao), dao = Vector3.Dot(d, ao);
        float denominator = abab - abd * abd;
        float s, u;
        if (denominator < 1e-8f) { u = 0; s = -dao; }
        else
        {
            u = Math.Clamp((abao - abd * dao) / denominator, 0, 1);
            s = Vector3.Dot(a + ab * u - o, d);
        }
        if (s < 0) s = 0;
        // Refine: the segment point closest to the ray point.
        var onRay = o + d * s;
        u = abab > 0 ? Math.Clamp(Vector3.Dot(onRay - a, ab) / abab, 0, 1) : 0;
        var onSegment = a + ab * u;
        float tc = Vector3.Dot(onSegment - o, d);
        if (tc < 0) return false;
        float d2 = (onSegment - (o + d * tc)).LengthSquared();
        if (d2 > r * r) return false;
        t = MathF.Max(0, tc - MathF.Sqrt(r * r - d2));
        return true;
    }

    /// <summary>
    /// Points along the trunk that are thick enough to stop a walking body, up to <paramref name="maxHeight"/> above the
    /// base, every half block: the block cells they fall in count as solid for movement.
    /// </summary>
    public IEnumerable<Vector3> TrunkCollisionPoints(float minRadius = 0.14f, float maxHeight = 6f) => TrunkCollisionPoints(Trunk, minRadius, maxHeight);

    /// <summary>Points along <paramref name="trunk"/> (every half block up to <paramref name="maxHeight"/>) where it is thick enough to block walking.</summary>
    public static IEnumerable<Vector3> TrunkCollisionPoints(TreeBranch trunk, float minRadius = 0.14f, float maxHeight = 6f)
    {
        if (trunk.Length <= 0) yield break;
        for (float along = 0.1f; along <= Math.Min(trunk.Length, maxHeight); along += 0.5f)
        {
            var (point, radius, _) = trunk.At(along / trunk.Length);
            if (radius >= minRadius) yield return point;
        }
    }

    private static float PolylineLength(Vector3[] points)
    {
        float length = 0;
        for (int i = 1; i < points.Length; i++) length += Vector3.Distance(points[i - 1], points[i]);
        return length;
    }

    /// <summary>Turns <paramref name="axis"/> by <paramref name="angle"/> toward the side given by <paramref name="azimuth"/> (around the axis).</summary>
    internal static Vector3 Tilt(Vector3 axis, float azimuth, float angle)
    {
        var (side, other) = Basis(axis);
        var toward = side * MathF.Cos(azimuth) + other * MathF.Sin(azimuth);
        return Vector3.Normalize(axis * MathF.Cos(angle) + toward * MathF.Sin(angle));
    }

    // Like Tilt, but the side direction is kept horizontal (conifer sprays lie flat).
    private static Vector3 FlatTilt(Vector3 axis, float azimuth, float angle)
    {
        var flatAxis = new Vector3(axis.X, 0, axis.Z);
        if (flatAxis.LengthSquared() < 1e-6f) return Tilt(axis, azimuth, angle);
        flatAxis = Vector3.Normalize(flatAxis);
        var side = new Vector3(-flatAxis.Z, 0, flatAxis.X) * MathF.Sign(azimuth == 0 ? 1 : azimuth);
        return Vector3.Normalize(axis * MathF.Cos(angle) + side * MathF.Sin(angle) - Vector3.UnitY * 0.05f);
    }

    private static Vector3 Wiggle(Vector3 dir, ref TreeRandom r, float amount) =>
        Vector3.Normalize(Tilt(dir, r.Float() * MathF.Tau, amount * r.Float()));

    /// <summary>Two unit vectors perpendicular to <paramref name="axis"/> and to each other.</summary>
    internal static (Vector3 Side, Vector3 Other) Basis(Vector3 axis)
    {
        var helper = MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var side = Vector3.Normalize(Vector3.Cross(helper, axis));
        return (side, Vector3.Cross(axis, side));
    }
}

/// <summary>Small deterministic random stream (SplitMix64), the same on every platform.</summary>
public struct TreeRandom(ulong seed)
{
    private ulong _state = seed * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;

    public uint Next()
    {
        ulong z = _state += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (uint)((z ^ (z >> 31)) >> 32);
    }

    /// <summary>0 (inclusive) to 1 (exclusive).</summary>
    public float Float() => (Next() >> 8) / 16777216f;
    /// <summary>-1 to 1.</summary>
    public float Signed() => Float() * 2 - 1;

    /// <summary>Key of child number <paramref name="child"/> of the branch with key <paramref name="parent"/>.</summary>
    public static uint Hash(uint parent, uint child)
    {
        uint h = parent * 0x9E3779B1u ^ child * 0x85EBCA77u ^ 0xC2B2AE3Du;
        h ^= h >> 15; h *= 0x2C1B3C6Du;
        h ^= h >> 12; h *= 0x297A2D39u;
        h ^= h >> 15;
        return h == 0 ? 1 : h;
    }

    /// <summary>Base-2 radical inverse: 1/2, 1/4, 3/4, 1/8, ... each new value lands in the largest gap.</summary>
    public static float VanDerCorput(int n)
    {
        float result = 0, f = 0.5f;
        while (n > 0) { result += f * (n & 1); n >>= 1; f *= 0.5f; }
        return result;
    }
}
