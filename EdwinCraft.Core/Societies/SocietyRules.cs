using System.Text.Json;
using System.Text.Json.Serialization;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Terrain.Planet;
using EdwinCraft.Core.Terrain.Structures;

namespace EdwinCraft.Core.Societies;

/// <summary>Something settlements store and trade.</summary>
/// <param name="Worth">The value of one when neither side lacks it.</param>
/// <param name="Room">How much of the store it may fill; 1 is the usual share.</param>
/// <param name="Items">The blocks and items players bring as this good, and how much of it one of them is.</param>
/// <param name="PaysWith">The one of them players are paid with, 0 for none.</param>
public sealed record Good(string Id, float Need, float NeedPerPerson, float Worth, float Room, IReadOnlyDictionary<ushort, float> Items, ushort PaysWith)
{
    /// <summary>What so many people want to have in the store.</summary>
    public float NeedOf(float people) => MathF.Max(1, Need + NeedPerPerson * people);
}

/// <summary>Where a job is done, which decides what limits it (<see cref="Economy"/>).</summary>
public enum WorkPlace { Fields, Forest, Wild, Rock, Ore, Workshop, Site }

/// <param name="Gives">The good it brings, -1 for none.</param>
/// <param name="PerDay">What one worker with bare hands gets on a good place.</param>
/// <param name="Tool">The number of the kind of tool that helps, -1 for none.</param>
/// <param name="Usual">The share of the workers who do it when nothing presses.</param>
public sealed record Job(string Id, WorkPlace At, int Gives, float PerDay, int Tool, float Usual);

/// <summary>A quality of tools, from wooden to iron.</summary>
/// <param name="Cost">By good.</param>
/// <param name="Speed">By kind of tool, as in the block file.</param>
/// <param name="Uses">By kind of tool, as in the block file.</param>
/// <param name="Items">By kind of tool: the block, 0 where there is none.</param>
public sealed record ToolClass(string Id, float[] Cost, float Effort, float[] Speed, float[] Uses, ushort[] Items);

/// <param name="Seconds">From sowing to harvest on a dry field.</param>
/// <param name="Food">What a plot gives to eat, in days of one person.</param>
/// <param name="Seeds">What a plot gives to sow again; sowing one takes 1.</param>
public sealed record Crop(string Id, float Seconds, float Food, float Seeds, Habitat Habitat);

/// <param name="Sheltered">Whether the climate outside does not matter.</param>
public sealed record FieldLevel(float Plots, float Pace, float Yield, bool Sheltered);

/// <param name="Cost">By good.</param>
/// <param name="Effort">Days of work.</param>
/// <param name="Replaces">The building it is made from, -1 for none.</param>
/// <param name="Look">The structure files it may look like, or <see cref="HomeLook"/> for the houses of the biome; empty for one nobody sees.</param>
/// <param name="City">What it is among the buildings of a city (<see cref="CityUse"/>), whose free lots it may take; null where it only stands outside.</param>
public sealed record Building(string Id, float[] Cost, float Effort, float Housing, float Room, float Seats, FieldLevel? Field, int Replaces, IReadOnlyList<string> Look, string? City = null)
{
    /// <summary>Stands for all houses people live in where the settlement is.</summary>
    public const string HomeLook = "home";
}

/// <param name="Goals">How much each goal counts, by its name (<see cref="ILeaderGoal.Id"/>).</param>
/// <param name="Trade">How gladly it trades, 0..1.</param>
public sealed record Personality(string Id, IReadOnlyDictionary<string, float> Goals, float Trade)
{
    public float WeightOf(string goal) => Goals.GetValueOrDefault(goal);
}

/// <summary>
/// What settlements know: goods, jobs, tools, crops, buildings and characters, from
/// <c>Content/&lt;Namespace&gt;/Societies/*.json</c>. All files together make one set, so a mod adds a file with what is new.
/// Everything is asked for by its number in these lists. Cannot change, so every thread may read it.
/// </summary>
public sealed class SocietyRules
{
    public const string Folder = "Societies";
    /// <summary>The one good the rules need to know: people eat it.</summary>
    public const string FoodId = "food";

    public required IReadOnlyList<Good> Goods { get; init; }
    public required IReadOnlyList<Job> Jobs { get; init; }
    /// <summary>Kinds of tools: "axe".</summary>
    public required IReadOnlyList<string> ToolKinds { get; init; }
    /// <summary>Worst first.</summary>
    public required IReadOnlyList<ToolClass> Tools { get; init; }
    public required IReadOnlyList<Crop> Crops { get; init; }
    public required IReadOnlyList<Building> Buildings { get; init; }
    public required IReadOnlyList<Personality> Personalities { get; init; }
    public required IReadOnlyList<string> FirstNames { get; init; }
    public required IReadOnlyList<string> SecondNames { get; init; }
    public int Food { get; private init; }

    /// <summary>Which good a block or item is for a settlement and how much of it; null when nobody has a use for it.</summary>
    public (int Good, float Amount)? GoodOf(ushort item)
    {
        for (int good = 0; good < Goods.Count; good++) if (Goods[good].Items.TryGetValue(item, out float amount)) return (good, amount);
        return null;
    }

    /// <summary>The number of a building that others or the founding need by name; -1 when a mod took it out.</summary>
    public int BuildingAt(string id) => IndexOf(Buildings, building => building.Id == id);

    private sealed class RulesFile
    {
        public List<GoodFile> Goods { get; set; } = [];
        public List<JobFile> Jobs { get; set; } = [];
        public List<ToolFile> Tools { get; set; } = [];
        public List<CropFile> Crops { get; set; } = [];
        public List<BuildingFile> Buildings { get; set; } = [];
        public List<PersonalityFile> Personalities { get; set; } = [];
        public NamesFile Names { get; set; } = new([], []);
    }

    private sealed record GoodFile(string Id, float Need = 0, float NeedPerPerson = 0, float Worth = 1, float Room = 1, Dictionary<string, float>? Items = null, string? PaysWith = null, float PerFood = 0);
    private sealed record JobFile(string Id, WorkPlace At, float PerDay, float Usual, string? Gives = null, string? Tool = null);
    private sealed record ToolFile(string Id, Dictionary<string, float> Cost, float Effort, Dictionary<string, string> Items);
    private sealed record CropFile(string Id, string Seed, float Food, Habitat? Habitat = null);
    private sealed record FieldFile(float Plots, float Pace = 1, float Yield = 1, bool Sheltered = false);
    private sealed record BuildingFile(string Id, Dictionary<string, float> Cost, float Effort, float Housing = 0, float Room = 0, float Seats = 0, FieldFile? Field = null, string? Replaces = null, string[]? Look = null, string? City = null);
    private sealed record PersonalityFile(string Id, Dictionary<string, float> Goals, float Trade = 0.5f);
    private sealed record NamesFile(List<string>? First, List<string>? Second);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    /// <summary>The rules of the content in use; null when it has none, as nothing can live without goods and jobs.</summary>
    /// <exception cref="InvalidDataException">Something in the files makes no sense.</exception>
    public static SocietyRules? Load(BlockRegistry registry, string? contentRoot = null)
    {
        var all = new RulesFile();
        List<string> first = [], second = [];
        foreach (var file in ContentFolders.Files(Folder, contentRoot))
        {
            var one = file.Read(text => JsonSerializer.Deserialize<RulesFile>(text, JsonOptions)) ?? new();
            all.Goods.AddRange(one.Goods);
            all.Jobs.AddRange(one.Jobs);
            all.Tools.AddRange(one.Tools);
            all.Crops.AddRange(one.Crops);
            all.Buildings.AddRange(one.Buildings);
            all.Personalities.AddRange(one.Personalities);
            first.AddRange(one.Names.First ?? []);
            second.AddRange(one.Names.Second ?? []);
        }
        if (all.Goods.Count == 0) return null;
        return new Reader(all, registry).Read(first, second);
    }

    // Turns names into numbers and checks them.
    private sealed class Reader(RulesFile file, BlockRegistry registry)
    {
        private readonly string[] _kinds = [.. file.Tools.SelectMany(tool => tool.Items.Keys).Distinct().Order(StringComparer.Ordinal)];

        public SocietyRules Read(List<string> first, List<string> second)
        {
            Distinct("good", file.Goods.Select(good => good.Id));
            Distinct("job", file.Jobs.Select(job => job.Id));
            Distinct("tool", file.Tools.Select(tool => tool.Id));
            Distinct("crop", file.Crops.Select(crop => crop.Id));
            Distinct("building", file.Buildings.Select(building => building.Id));
            Distinct("personality", file.Personalities.Select(personality => personality.Id));
            Check(file.Jobs.Count > 0 && file.Personalities.Count > 0 && first.Count > 0 && second.Count > 0, "needs jobs, personalities and names");
            foreach (var good in file.Goods) Check(good.Worth > 0 && good.Room > 0 && good.Need >= 0 && good.NeedPerPerson >= 0, $"good '{good.Id}' has an impossible number");
            var crops = file.Crops.Select(ReadCrop).OfType<Crop>().ToArray();
            return new SocietyRules
            {
                Goods = [.. file.Goods.Select(ReadGood)],
                Food = GoodAt(FoodId),
                Jobs = [.. file.Jobs.Select(ReadJob)],
                ToolKinds = _kinds,
                Tools = [.. file.Tools.Select(ReadTool)],
                Crops = crops,
                Buildings = [.. file.Buildings.Select(ReadBuilding)],
                Personalities = [.. file.Personalities.Select(p => new Personality(p.Id, p.Goals, Math.Clamp(p.Trade, 0, 1)))],
                FirstNames = first,
                SecondNames = second
            };
        }

        private Good ReadGood(GoodFile good)
        {
            var items = new Dictionary<ushort, float>();
            // Whatever can be eaten feeds them as it does a player, also what a mod adds.
            if (good.PerFood > 0)
                for (int id = 1; id < registry.BlockCount; id++) if (registry.GetFood((ushort)id) is > 0 and var food) items[(ushort)id] = food * good.PerFood;
            foreach (var (name, amount) in good.Items ?? [])
            {
                Check(amount > 0, $"'{name}' of good '{good.Id}' is worth nothing");
                if (registry.TryGetBlockId(name, out ushort id)) items[id] = amount;
            }
            ushort pays = 0;
            if (good.PaysWith != null && registry.TryGetBlockId(good.PaysWith, out ushort item))
            {
                Check(items.ContainsKey(item), $"good '{good.Id}' pays with '{good.PaysWith}', which is not one of its items");
                pays = item;
            }
            return new Good(good.Id, good.Need, good.NeedPerPerson, good.Worth, good.Room, items, pays);
        }

        private Job ReadJob(JobFile job)
        {
            Check(job.PerDay > 0 && job.Usual >= 0, $"job '{job.Id}' has an impossible number");
            int gives = job.Gives is { } good ? GoodAt(good) : -1;
            Check(gives >= 0 || job.At is WorkPlace.Workshop or WorkPlace.Site, $"job '{job.Id}' gives nothing");
            return new Job(job.Id, job.At, gives, job.PerDay, job.Tool is { } tool ? Array.IndexOf(_kinds, tool) : -1, job.Usual);
        }

        private ToolClass ReadTool(ToolFile tool)
        {
            Check(tool.Effort > 0, $"tool '{tool.Id}' needs an effort above 0");
            float[] speed = new float[_kinds.Length], uses = new float[_kinds.Length];
            ushort[] items = new ushort[_kinds.Length];
            for (int kind = 0; kind < _kinds.Length; kind++)
            {
                // A tool that is missing is as good as bare hands, so nobody makes it.
                speed[kind] = 1;
                if (!tool.Items.TryGetValue(_kinds[kind], out string? name) || !registry.TryGetBlockId(name, out ushort id)) continue;
                var item = registry.Tools.FirstOrDefault(t => t.Id == id) ?? throw new InvalidDataException($"Societies: '{name}' is no tool");
                (speed[kind], uses[kind], items[kind]) = (item.Speed, item.Uses, id);
            }
            return new ToolClass(tool.Id, CostOf(tool.Cost), tool.Effort, speed, uses, items);
        }

        // Growing time and harvest are those the player's fields have.
        private Crop? ReadCrop(CropFile crop)
        {
            if (!registry.TryGetBlockId(crop.Seed, out ushort seed)) return null;
            ushort plant = registry.PlantOf(seed);
            Check(plant != 0, $"'{crop.Seed}' of crop '{crop.Id}' grows into nothing");
            float seconds = 0;
            for (int stage = 0; registry.SlowChangeOf(plant) is { } change && stage < 32; stage++) (seconds, plant) = (seconds + change.Seconds, change.Into);
            Check(seconds > 0, $"crop '{crop.Id}' does not grow");
            float seeds = 0, pieces = 0;
            foreach (var drop in registry.DropsOf(plant) ?? [])
            {
                float mean = drop.Chance * (1 + drop.Count) / 2;
                if (drop.Block == seed) seeds += mean;
                else pieces += mean;
            }
            // What is its own seed is eaten but for what is sown again.
            if (pieces == 0) (pieces, seeds) = (MathF.Max(0, seeds - SeedReserve), MathF.Min(seeds, SeedReserve));
            Check(crop.Food > 0 && pieces > 0, $"crop '{crop.Id}' feeds nobody");
            return new Crop(crop.Id, seconds, pieces * crop.Food, seeds, (crop.Habitat ?? new()).Checked());
        }

        private Building ReadBuilding(BuildingFile building)
        {
            Check(building.Effort > 0, $"building '{building.Id}' needs an effort above 0");
            Check(building.Field is null or { Plots: > 0, Pace: > 0, Yield: > 0 }, $"the field of '{building.Id}' has an impossible number");
            int replaces = building.Replaces == null ? -1 : file.Buildings.FindIndex(b => b.Id == building.Replaces);
            Check(building.Replaces == null || replaces >= 0, $"'{building.Id}' replaces the unknown building '{building.Replaces}'");
            var field = building.Field is { } f ? new FieldLevel(f.Plots, f.Pace, f.Yield, f.Sheltered) : null;
            return new Building(building.Id, CostOf(building.Cost), building.Effort, building.Housing, building.Room, building.Seats, field, replaces, building.Look ?? [], building.City);
        }

        private float[] CostOf(Dictionary<string, float> cost)
        {
            float[] amounts = new float[file.Goods.Count];
            foreach (var (good, amount) in cost)
            {
                Check(amount >= 0, $"a cost of '{good}' is below 0");
                amounts[GoodAt(good)] = amount;
            }
            return amounts;
        }

        private int GoodAt(string id) => file.Goods.FindIndex(good => good.Id == id) is >= 0 and var at ? at : throw new InvalidDataException($"Societies: there is no good '{id}'");

        private static void Distinct(string what, IEnumerable<string> ids)
        {
            var seen = new HashSet<string>();
            foreach (string id in ids) Check(seen.Add(id), $"{what} '{id}' appears twice");
        }

        private static void Check(bool fine, string problem)
        {
            if (!fine) throw new InvalidDataException("Societies: " + problem);
        }
    }

    // Of plants that are their own seed: kept back per harvested plot, a little more than sowing takes.
    private const float SeedReserve = 1.25f;

    internal static int IndexOf<T>(IReadOnlyList<T> list, Func<T, bool> wanted)
    {
        for (int i = 0; i < list.Count; i++) if (wanted(list[i])) return i;
        return -1;
    }
}
