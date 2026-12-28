using System.Numerics;
using System.Text.Json;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Content;

namespace EdwinCraft.Core.Giants;

/// <summary>
/// One leg: two bones that <see cref="TwoBones"/> turns, and what stands on the ground at their end. Points are in the model's space.
/// </summary>
/// <param name="Sole">The part below the lower bone that stays flat on the ground; -1 when the bone itself ends in a tip.</param>
/// <param name="Foot">Where the lower bone ends while the model rests: the tip, or the joint of the sole.</param>
/// <param name="Ankle">Height of that point above the ground.</param>
/// <param name="Group">Legs of one group step together.</param>
public sealed record GiantLegKind(int Upper, int Lower, int Sole, Vector3 Hip, Vector3 Knee, Vector3 Foot, float Ankle, int Group, float Radius);

/// <summary>A capsule around a part of the body, in the model's space: it stays out of blocks (<paramref name="Hull"/>), and one can hit it.</summary>
/// <param name="Damage">How much of a hit there counts.</param>
/// <param name="Tool">Kind of tool that does more harm there; null when none does.</param>
public sealed record GiantBodyPart(int Part, Vector3 From, Vector3 To, float Radius, float Damage, string? Tool, bool Hull);

public enum GiantAttackKind
{
    /// <summary>The leg that is nearest to the target rises and comes down on it.</summary>
    Stamp,
    /// <summary>An arm comes down on it.</summary>
    Slam,
    /// <summary>It jumps there.</summary>
    Leap
}

/// <summary>The bones of the arm for a <see cref="GiantAttackKind.Slam"/>.</summary>
public sealed record GiantArm(int Upper, int Lower, Vector3 Shoulder, Vector3 Elbow, Vector3 Hand);

/// <param name="From">Distance to the target from which on it is used, up to <paramref name="To"/>.</param>
/// <param name="WindUp">Seconds from its start to the impact: the time to get away. The spot is chosen halfway.</param>
/// <param name="Seconds">Seconds from its start to its end.</param>
/// <param name="Rest">Seconds until the next one of this kind.</param>
/// <param name="Damage">Half hearts in the middle of the impact.</param>
/// <param name="Strength">Hardness of the hardest block that breaks in the middle of the impact.</param>
/// <param name="Crouch">How high it stands during it, as a part of its normal height.</param>
public sealed record GiantAttack(GiantAttackKind Kind, float From, float To, float WindUp, float Seconds, float Rest, float Damage, float Radius,
    float Strength, float Crouch, GiantArm? Arm);

public sealed record GiantSounds(string? Step, string? Impact, string? Hurt, string? Die, string? Appear);

/// <summary>
/// A kind of giant: a character model and the <c>"giant"</c> block of its file in <c>Content/&lt;Namespace&gt;/Giants</c> (docs/giants.md).
/// Lengths are in blocks, points in the model's own space.
/// </summary>
public sealed class GiantKind
{
    public const string Folder = "Giants";

    public required string Name { get; init; }
    public required CharacterModel Model { get; init; }
    public required float Health { get; init; }
    /// <summary>The block that calls it, and what it leaves behind.</summary>
    public string? Summon { get; init; }
    public IReadOnlyList<(string Item, int Count)> Drops { get; init; } = [];
    /// <summary>The part the legs hang on, and where it is while the model rests.</summary>
    public required int Root { get; init; }
    public required Vector3 RootAt { get; init; }
    public required IReadOnlyList<GiantLegKind> Legs { get; init; }
    public required float LegHealth { get; init; }
    public string? LegTool { get; init; }
    /// <summary>Seconds it stays on its knees when a leg gives way; 0 for one that loses the leg and walks on with the others.</summary>
    public float KneelSeconds { get; init; }
    /// <summary>How high it is on its knees, as a part of its normal height.</summary>
    public float Kneel { get; init; }
    public required IReadOnlyList<GiantBodyPart> Body { get; init; }
    public required IReadOnlyList<GiantAttack> Attacks { get; init; }
    public required GiantSounds Sounds { get; init; }
    /// <summary>Fastest turn, in radians per second.</summary>
    public required float Turn { get; init; }
    /// <summary>Highest ledge it steps up or down.</summary>
    public required float Climb { get; init; }
    /// <summary>How far it lifts its body to get over something.</summary>
    public required float Raise { get; init; }
    /// <summary>Hardness of the hardest block it walks through.</summary>
    public required float Strength { get; init; }
    /// <summary>Hardness it breaks per second while it does so.</summary>
    public required float Power { get; init; }
    /// <summary>Height it stands at, as a part of the height the model rests at.</summary>
    public required float Stand { get; init; }
    /// <summary>How far the body leans over the legs that stand, 0 to 1.</summary>
    public required float Sway { get; init; }
    public required float StepSeconds { get; init; }
    /// <summary>How far a foot may be away from its place before it steps.</summary>
    public required float StepLength { get; init; }
    public required float StepLift { get; init; }
    /// <summary>Legs that must stand; with fewer it falls.</summary>
    public required int LeastLegs { get; init; }

    public float Scale => Model.Scale;
    public float WalkSpeed => Model.WalkSpeed;
    /// <summary>How far the farthest foot is from the middle, in blocks.</summary>
    public float Reach { get; private init; }

    /// <summary>Loads every giant of the game and its mods, by name; tells and skips broken files.</summary>
    public static IReadOnlyDictionary<string, GiantKind> LoadContent()
    {
        var kinds = new Dictionary<string, GiantKind>(StringComparer.Ordinal);
        foreach (var file in ContentFolders.Files(Folder))
        {
            try { kinds[file.Name] = Parse(file.ReadText(), file.Name, Path.GetDirectoryName(file.Path)); }
            catch (Exception e) when (e is FormatException or IOException) { Console.Error.WriteLine($"[Giants] {e.Message}"); }
        }
        return kinds;
    }

    /// <summary>Reads and checks a file; throws <see cref="FormatException"/> naming the problem.</summary>
    /// <param name="directory">Folder of the file, for its mesh.</param>
    public static GiantKind Parse(string json, string name, string? directory = null)
    {
        var model = CharacterModel.Parse(json, name, directory);
        try
        {
            var file = JsonSerializer.Deserialize<ModelFile>(json, Options)?.Giant ?? throw new FormatException("needs a \"giant\" block");
            return Build(file, name, model);
        }
        catch (Exception e) when (e is FormatException or JsonException) { throw new FormatException($"Giant '{name}': {e.Message}", e); }
    }

    private static GiantKind Build(GiantFile file, string name, CharacterModel model)
    {
        int Part(string? part) => part != null && model.PartIndex(part) is >= 0 and var index ? index : throw new FormatException($"there is no part '{part}'");
        Vector3 Rest(int part) => part < 0 ? Vector3.Zero : model.Parts[part].Pivot + Rest(model.Parts[part].Parent);

        float scale = model.Scale;
        int root = Part(file.Root);
        if (file.Legs is not { Count: >= 2 }) throw new FormatException("needs at least two legs");
        var legs = file.Legs.Select(leg =>
        {
            int upper = Part(leg.Upper), lower = Part(leg.Lower), sole = leg.Sole == null ? -1 : Part(leg.Sole);
            if (model.Parts[lower].Parent != upper || sole >= 0 && model.Parts[sole].Parent != lower) throw new FormatException($"the bones of leg '{leg.Upper}' do not hang on each other");
            var foot = sole >= 0 ? Rest(sole) : Point(leg.Foot, "foot");
            return new GiantLegKind(upper, lower, sole, Rest(upper), Rest(lower), foot, foot.Y, leg.Group, Positive(leg.Radius, "leg radius"));
        }).ToArray();
        var steps = file.Steps ?? new();
        if (steps.Least < 1 || steps.Least > legs.Length) throw new FormatException("steps least must be 1 to the number of legs");
        return new GiantKind
        {
            Name = name, Model = model, Root = root, RootAt = Rest(root), Legs = legs,
            Health = Positive(file.Health, "health"), LegHealth = Positive(file.LegHealth, "legHealth"), LegTool = file.LegTool, KneelSeconds = MathF.Max(0, file.KneelSeconds), Kneel = Math.Clamp(file.Kneel, 0.1f, 1),
            Summon = file.Summon?.Trim().ToLowerInvariant(), Drops = [.. (file.Drops ?? []).Select(d => (d.Key.Trim().ToLowerInvariant(), Math.Max(1, d.Value)))],
            Body = [.. (file.Body ?? []).Select(b => new GiantBodyPart(Part(b.Part), Point(b.From, "body from"), Point(b.To ?? b.From, "body to"), Positive(b.Radius, "body radius"), b.Damage, b.Tool, b.Hull))],
            Attacks = [.. (file.Attacks ?? []).Select(a => Attack(a))],
            Sounds = file.Sounds ?? new(null, null, null, null, null),
            Turn = Positive(file.TurnDegrees, "turnDegrees") * MathF.PI / 180, Climb = Positive(file.Climb, "climb"), Raise = MathF.Max(0, file.Raise),
            Strength = MathF.Max(0, file.Strength), Power = Positive(file.Power, "power"),
            Stand = file.Stand is > 0 and <= 1 ? file.Stand : throw new FormatException("stand must be above 0 and at most 1"), Sway = Math.Clamp(file.Sway, 0, 1),
            StepSeconds = Positive(steps.Seconds, "steps seconds"), StepLength = Positive(steps.Length, "steps length"), StepLift = MathF.Max(0, steps.Lift), LeastLegs = steps.Least,
            Reach = legs.Max(leg => new Vector2(leg.Foot.X, leg.Foot.Z).Length()) * scale
        };

        GiantAttack Attack(AttackFile a)
        {
            if (!Enum.TryParse<GiantAttackKind>(a.Kind, ignoreCase: true, out var kind)) throw new FormatException($"unknown attack '{a.Kind}'");
            if (!(a.WindUp > 0 && a.Seconds >= a.WindUp)) throw new FormatException("an attack needs a windUp above 0 and at least as many seconds");
            GiantArm? arm = null;
            if (kind == GiantAttackKind.Slam)
            {
                int upper = Part(a.Upper), lower = Part(a.Lower);
                arm = new GiantArm(upper, lower, Rest(upper), Rest(lower), Point(a.Hand, "hand"));
            }
            return new GiantAttack(kind, a.From, a.To, a.WindUp, a.Seconds, a.Rest, a.Damage, Positive(a.Radius, "attack radius"), a.Strength,
                a.Crouch is > 0 and <= 1 ? a.Crouch : throw new FormatException("crouch must be above 0 and at most 1"), arm);
        }
    }

    private static float Positive(float value, string what) => value > 0 && float.IsFinite(value) ? value : throw new FormatException($"{what} must be above 0");
    private static Vector3 Point(float[]? p, string what) => p is [var x, var y, var z] ? new(x, y, z) : throw new FormatException($"{what} needs three numbers");

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    // File layout, kept apart from the checked types above. The rest of the file belongs to CharacterModel.
    private sealed class ModelFile
    {
        public GiantFile? Giant { get; set; }
    }

    private sealed class GiantFile
    {
        public float Health { get; set; }
        public string? Summon { get; set; }
        public Dictionary<string, int>? Drops { get; set; }
        public string? Root { get; set; }
        public float TurnDegrees { get; set; } = 60;
        public float Climb { get; set; } = 2;
        public float Raise { get; set; }
        public float Strength { get; set; } = 1;
        public float Power { get; set; } = 8;
        public float Stand { get; set; } = 1;
        public float Sway { get; set; }
        public StepsFile? Steps { get; set; }
        public List<LegFile>? Legs { get; set; }
        public float LegHealth { get; set; } = 10;
        public string? LegTool { get; set; }
        public float KneelSeconds { get; set; }
        public float Kneel { get; set; } = 0.5f;
        public List<BodyFile>? Body { get; set; }
        public List<AttackFile>? Attacks { get; set; }
        public GiantSounds? Sounds { get; set; }
    }

    private sealed class StepsFile
    {
        public float Seconds { get; set; } = 0.4f;
        public float Length { get; set; } = 1.5f;
        public float Lift { get; set; } = 0.8f;
        public int Least { get; set; } = 1;
    }

    private sealed class LegFile
    {
        public string? Upper { get; set; }
        public string? Lower { get; set; }
        public string? Sole { get; set; }
        public float[]? Foot { get; set; }
        public int Group { get; set; }
        public float Radius { get; set; }
    }

    private sealed class BodyFile
    {
        public string? Part { get; set; }
        public float[]? From { get; set; }
        public float[]? To { get; set; }
        public float Radius { get; set; }
        public float Damage { get; set; } = 1;
        public string? Tool { get; set; }
        public bool Hull { get; set; } = true;
    }

    private sealed class AttackFile
    {
        public string? Kind { get; set; }
        public float From { get; set; }
        public float To { get; set; }
        public float WindUp { get; set; }
        public float Seconds { get; set; }
        public float Rest { get; set; }
        public float Damage { get; set; }
        public float Radius { get; set; }
        public float Strength { get; set; }
        public float Crouch { get; set; } = 1;
        public string? Upper { get; set; }
        public string? Lower { get; set; }
        public float[]? Hand { get; set; }
    }
}
