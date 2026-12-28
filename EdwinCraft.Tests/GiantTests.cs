using System.Numerics;
using EdwinCraft.Core.Giants;

namespace EdwinCraft.Tests;

public class GiantTests
{
    private const float Tick = 1 / 20f;

    /// <summary>A world of stone or dirt up to a height that depends on the place, with single blocks on top of it.</summary>
    private sealed class Ground(Func<int, int, int> height, float hardness = 1) : IGiantGround
    {
        public Dictionary<(int X, int Y, int Z), float> Blocks { get; } = [];
        public List<(int X, int Y, int Z)> Broken { get; } = [];
        public int LoadedTo { get; set; } = 1000;

        public float? Hardness(int x, int y, int z) =>
            Math.Abs(x) > LoadedTo || Math.Abs(z) > LoadedTo ? null : Blocks.TryGetValue((x, y, z), out float block) ? block : y < height(x, z) ? hardness : 0;
        public bool IsFluid(int x, int y, int z) => false;
        public float Burns(int x, int y, int z) => 0;
        public void Break(int x, int y, int z)
        {
            Assert.True(Hardness(x, y, z) < float.PositiveInfinity, "a protected block was broken");
            Blocks[(x, y, z)] = 0;
            Broken.Add((x, y, z));
        }
    }

    // Hills of up to a few blocks with steps of one, the same every time.
    private static int Hills(int x, int z) => 10 + (int)MathF.Round(MathF.Sin(x * 0.21f) * 2 + MathF.Cos(z * 0.17f) * 2 + MathF.Sin((x + z) * 0.09f));

    private static readonly IReadOnlyDictionary<string, GiantKind> Kinds = GiantKind.LoadContent();

    public static TheoryData<string> Names => ["giant_knight", "giant_spider"];

    private static Giant Create(string kind, IGiantGround ground, Vector3 place, float yaw = 0) =>
        new(Kinds[kind], place, yaw, ground, new Demolition(ground), new Random(1));

    private static void Rest(Giant giant)
    {
        for (int i = 0; i < 20; i++) giant.Tick(Tick, null);
    }

    // Blocks a part of the body that must stay out of them is deep in.
    private static int Clipping(Giant giant, Ground ground)
    {
        var cells = new HashSet<(int X, int Y, int Z)>();
        foreach (var (shape, body, _) in giant.Shapes())
            if (body >= 0 && giant.Kind.Body[body].Hull)
                new Footing(ground).Collect(shape with { Radius = shape.Radius * 0.6f }, cells);
        return cells.Count(c => ground.Hardness(c.X, c.Y, c.Z) > Footing.Trample);
    }

    [Theory, MemberData(nameof(Names))]
    public void WalksOverHillsWithoutClippingAndWithoutSlidingFeet(string kind)
    {
        var ground = new Ground(Hills);
        var giant = Create(kind, ground, new(0.5f, Hills(0, 0), 0.5f));
        var target = new Vector3(8, Hills(8, 60), 60);
        var feet = new Dictionary<GiantLeg, Vector3>();
        int clipped = 0, hanging = 0, looks = 0, ticks = 0;
        for (; ticks < 1600 && Vector3.Distance(giant.Place, target) > 12; ticks++)
        {
            giant.Tick(Tick, giant.Place + Vector3.Normalize(target - giant.Place) * 30);
            // A leap is not walking.
            if (giant.State != GiantState.Walks) { feet.Clear(); continue; }
            clipped += Clipping(giant, ground) > 0 ? 1 : 0;
            foreach (var leg in giant.Legs)
            {
                if (leg.Stands && feet.TryGetValue(leg, out var before)) Assert.Equal(before, leg.Foot);
                if (leg.Stands) feet[leg] = leg.Foot;
                else feet.Remove(leg);
                if (!leg.Stands) continue;
                looks++;
                // The drawn foot is where the leg says, so it touches the ground.
                var lower = giant.Kind.Legs.ToList().IndexOf(leg.Kind);
                var shape = giant.Shapes().Last(s => s.Leg == lower).Shape;
                if (Vector3.Distance(shape.To, leg.Foot + new Vector3(0, leg.Kind.Ankle * giant.Kind.Scale, 0)) > 0.35f) hanging++;
            }
        }
        Assert.True(Vector3.Distance(giant.Place, target) <= 12, $"came only to {giant.Place} ({giant.State})");
        Assert.True(clipped <= ticks / 50, $"in blocks in {clipped} of {ticks} ticks");
        Assert.True(hanging <= looks / 25, $"{hanging} of {looks} feet off the ground");
    }

    [Theory, MemberData(nameof(Names))]
    public void GoesAroundAWallItCannotBreak(string kind)
    {
        var ground = new Ground((_, _) => 10);
        for (int x = -7; x <= 7; x++) for (int y = 10; y < 26; y++) ground.Blocks[(x, y, 14)] = float.PositiveInfinity;
        var giant = Create(kind, ground, new(0.5f, 10, 0.5f));
        for (int i = 0; i < 1600 && giant.Place.Z < 18; i++)
        {
            giant.Tick(Tick, new(0, 10, 34));
            Assert.True(Clipping(giant, ground) == 0, $"in the wall after {i} ticks at {giant.Place}, {giant.State}, turned {giant.Yaw}: {string.Join("; ", giant.Shapes().Where(s => s.Body >= 0 && giant.Kind.Body[s.Body].Hull).Select(s => (s.Shape.To, s.Shape.Radius)))}");
        }
        Assert.True(giant.Place.Z >= 18, $"stuck at {giant.Place}");
    }

    [Theory, MemberData(nameof(Names))]
    public void BreaksThroughAWallOfSoftBlocks(string kind)
    {
        var ground = new Ground((_, _) => 10);
        for (int x = -40; x <= 40; x++) for (int y = 10; y < 26; y++) ground.Blocks[(x, y, 14)] = 1;
        var giant = Create(kind, ground, new(0.5f, 10, 0.5f));
        for (int i = 0; i < 1600 && giant.Place.Z < 18; i++) giant.Tick(Tick, new(0, 10, 34));
        Assert.True(giant.Place.Z >= 18, $"stuck at {giant.Place}");
        Assert.NotEmpty(ground.Broken);
    }

    [Fact]
    public void ASpiderLosesLegsAndGetsSlower()
    {
        var ground = new Ground((_, _) => 10);
        var giant = Create("giant_spider", ground, new(0.5f, 10, 0.5f));
        Rest(giant);
        int broken = 0;
        giant.LegBroke += (_, _) => broken++;
        float Walked()
        {
            var from = giant.Place;
            for (int i = 0; i < 60; i++) giant.Tick(Tick, giant.Place + new Vector3(0, 0, 30));
            return Vector3.Distance(from, giant.Place);
        }
        float whole = Walked();
        giant.Hit(-1, 0, giant.Kind.LegHealth);
        giant.Hit(-1, 6, giant.Kind.LegHealth);
        Assert.Equal(2, broken);
        Assert.InRange(Walked(), whole * 0.3f, whole * 0.9f);
        Assert.NotEqual(GiantState.Dies, giant.State);
    }

    [Fact]
    public void AKnightGoesDownOnItsKneesAndGetsUpAgain()
    {
        var giant = Create("giant_knight", new Ground((_, _) => 10), new(0.5f, 10, 0.5f));
        Rest(giant);
        float Head() => giant.Shapes().Max(s => s.Body >= 0 ? s.Shape.To.Y : 0);
        float standing = Head();
        giant.Hit(-1, 0, giant.Kind.LegHealth);
        Assert.Equal(GiantState.Kneels, giant.State);
        for (int i = 0; i < 40; i++) giant.Tick(Tick, null);
        Assert.True(Head() < standing - 1.5f, $"head at {Head()}, standing at {standing}");
        for (int i = 0; i < giant.Kind.KneelSeconds / Tick; i++) giant.Tick(Tick, null);
        Assert.Equal(GiantState.Walks, giant.State);
        Assert.All(giant.Legs, leg => Assert.False(leg.Broken));
    }

    [Theory, MemberData(nameof(Names))]
    public void FallsIntoAPitAndIsHurt(string kind)
    {
        bool open = false;
        var ground = new Ground((x, z) => open && Math.Abs(x) < 12 && Math.Abs(z) < 12 ? -10 : 10, 2);
        var giant = Create(kind, ground, new(0.5f, 10, 0.5f));
        Rest(giant);
        var impacts = new List<GiantImpact>();
        giant.Impacted += impacts.Add;
        open = true;
        for (int i = 0; i < 100; i++) giant.Tick(Tick, null);
        Assert.InRange(giant.Place.Y, -11, -8);
        Assert.True(giant.Health < giant.Kind.Health);
        Assert.NotEmpty(impacts);
    }

    [Theory, MemberData(nameof(Names))]
    public void AttacksWhoeverIsNear(string kind)
    {
        var giant = Create(kind, new Ground((_, _) => 10), new(0.5f, 10, 0.5f));
        Rest(giant);
        var impacts = new List<GiantImpact>();
        giant.Impacted += impacts.Add;
        var prey = new Vector3(1, 10, giant.Kind.Attacks[0].To * 0.8f);
        for (int i = 0; i < 200; i++) giant.Tick(Tick, prey);
        Assert.Contains(impacts, i => i.Damage > 0 && Vector2.Distance(new(i.Place.X, i.Place.Z), new(prey.X, prey.Z)) < i.Radius);
    }

    [Theory, MemberData(nameof(Names))]
    public void DiesAndIsGone(string kind)
    {
        var giant = Create(kind, new Ground((_, _) => 10), new(0.5f, 10, 0.5f));
        int died = 0;
        giant.Died += _ => died++;
        while (giant.Health > 0) giant.Hit(0, -1, 10);
        for (int i = 0; i < 200; i++) giant.Tick(Tick, null);
        Assert.Equal(1, died);
        Assert.Equal(GiantState.Gone, giant.State);
        Assert.False(giant.Hit(0, -1, 1));
    }

    [Theory, MemberData(nameof(Names))]
    public void StandsStillWhereTheWorldIsNotLoaded(string kind)
    {
        var ground = new Ground((_, _) => 10);
        var giant = Create(kind, ground, new(0.5f, 10, 0.5f));
        Rest(giant);
        ground.LoadedTo = -1;
        var place = giant.Place;
        for (int i = 0; i < 100; i++) giant.Tick(Tick, new(0, 10, 30));
        Assert.Equal(place, giant.Place);
    }

    [Fact]
    public void ACraterLeavesHardAndProtectedBlocks()
    {
        var ground = new Ground((_, _) => 10);
        ground.Blocks[(0, 9, 0)] = float.PositiveInfinity;
        ground.Blocks[(1, 9, 0)] = 5;
        var demolition = new Demolition(ground);
        demolition.Strike(new(0.5f, 10, 0.5f), 3, 2);
        for (int i = 0; i < 100; i++) demolition.Tick();
        Assert.NotEmpty(ground.Broken);
        Assert.DoesNotContain((0, 9, 0), ground.Broken);
        Assert.DoesNotContain((1, 9, 0), ground.Broken);
        Assert.All(ground.Broken, c => Assert.True(Vector3.Distance(new(c.X, c.Y, c.Z), new(0, 10, 0)) < 5));
    }

    [Theory, MemberData(nameof(Names))]
    public void TheHeadCanBeHitFromAfar(string kind)
    {
        var giant = Create(kind, new Ground((_, _) => 10), new(0.5f, 10, 0.5f));
        Rest(giant);
        int head = giant.Kind.Body.ToList().FindIndex(b => b.Damage > 2);
        var at = giant.Shapes().First(s => s.Body == head).Shape;
        var from = (at.From + at.To) / 2 + new Vector3(0, 0, 20);
        var hit = giant.Raycast(from, -Vector3.UnitZ, 30, 0);
        Assert.Equal(head, hit?.Body);
        float before = giant.Health;
        giant.Hit(head, -1, 2);
        Assert.Equal(before - 2 * giant.Kind.Body[head].Damage, giant.Health);
    }

    [Fact]
    public void IsSavedWithItsWounds()
    {
        string folder = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(folder, GiantWorld.FileName);
        try
        {
            var ground = new Ground((_, _) => 10);
            var world = new GiantWorld(Kinds, ground, new Random(1));
            var spider = world.Summon(Kinds["giant_spider"], new(5, 10, 5), 1);
            Assert.NotNull(spider);
            spider.Hit(-1, 2, spider.Kind.LegHealth);
            world.Save(file);

            var again = new GiantWorld(Kinds, ground, new Random(1));
            again.Load(file);
            again.Tick(Tick, new(0, 10, 0), false);
            var loaded = Assert.Single(again.All);
            Assert.True(loaded.Legs[2].Broken);
            Assert.Equal(spider.Health, loaded.Health, 3);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void SomeoneInsideALegIsPushedOut()
    {
        var world = new GiantWorld(Kinds, new Ground((_, _) => 10), new Random(1));
        var knight = world.Summon(Kinds["giant_knight"], new(0.5f, 10, 0.5f), 0)!;
        var foot = knight.Legs[0].Foot;
        Assert.NotEqual(default, world.Overlap(foot, 1.8f, 0.3f));
        Assert.Equal(default, world.Overlap(foot + new Vector3(15, 0, 0), 1.8f, 0.3f));
    }
}
