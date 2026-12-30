using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// A low-poly character: a small tree of rigid parts made of simple shapes, plus keyframe clips that turn
/// and move those parts. Loaded from a hand-written JSON file (see docs/characters.md). Immutable after loading.
/// Model space: +Y up, +Z forward, +X the character's left, feet centred on the origin, 1 unit = 1 block.
/// </summary>
public sealed class CharacterModel
{
    /// <summary>Most parts a model may have; the shader holds one matrix per part.</summary>
    public const int MaxParts = 32;

    public string Name { get; }
    /// <summary>Uniform size factor applied when drawing.</summary>
    public float Scale { get; }
    /// <summary>Walking speed in blocks per second for NPCs using this model.</summary>
    public float WalkSpeed { get; }
    /// <summary>Room it takes in the world (the file's "body" block); a person's by default.</summary>
    public CharacterBody Body { get; private init; } = CharacterBody.Person;
    /// <summary>Spawning and behaviour when used as an NPC (the file's "npc" block).</summary>
    public NpcTraits Npc { get; private init; } = NpcTraits.Default;
    /// <summary>Parts in file order; a parent always comes before its children.</summary>
    public IReadOnlyList<CharacterPart> Parts { get; }
    public IReadOnlyDictionary<string, CharacterClip> Clips { get; }
    /// <summary>Part that follows the look pitch (usually the head), or -1.</summary>
    public int LookPart { get; }
    /// <summary>The welded, textured mesh when the character comes from a .glb file; null for a model built from shapes.</summary>
    public GltfMesh? Skin { get; }
    /// <summary>The same figure as a young one, from the file's <c>npc.young</c> block; null for kinds without young.</summary>
    public CharacterModel? Young { get; private set; }
    /// <summary>What a young one becomes; null for everyone else.</summary>
    public CharacterModel? Grown { get; private init; }
    /// <summary>Size of <see cref="HeadPart"/> beside the rest of the body.</summary>
    public float HeadScale { get; private init; } = 1;
    /// <summary>The part that <see cref="HeadScale"/> is about, or -1.</summary>
    public int HeadPart { get; }
    /// <summary>Per part: model space to the part's rest frame. Skinning uses <c>InverseRest[i] * Pose[i]</c>.
    /// Identity for shape-built models, whose vertices are already relative to their part.</summary>
    public IReadOnlyList<Matrix4x4> InverseRest { get; }

    private CharacterModel(string name, float scale, float walkSpeed, IReadOnlyList<CharacterPart> parts,
        IReadOnlyDictionary<string, CharacterClip> clips, int lookPart, GltfMesh? skin)
    {
        Name = name; Scale = scale; WalkSpeed = walkSpeed; Parts = parts; Clips = clips; LookPart = lookPart; Skin = skin;
        HeadPart = PartIndex("head");
        InverseRest = skin == null
            ? parts.Select(_ => Matrix4x4.Identity).ToArray()
            : skin.JointRestPositions.Select(p => Matrix4x4.CreateTranslation(-p)).ToArray();
    }

    /// <summary>Name of the young of the kind <paramref name="name"/>: in saves, on the network and in the workbench.</summary>
    public static string YoungName(string name) => name + "_young";

    private static CharacterModel YoungOf(CharacterModel grown, YoungTraits young)
    {
        // Short legs take more steps.
        var clips = grown.Clips.ToDictionary(c => c.Key, c => c.Value.WithSpeed(c.Value.Speed * young.Scale), StringComparer.Ordinal);
        var body = grown.Body;
        // The larger head also reaches farther.
        float reach = young.Scale * (1 + (young.HeadScale - 1) / 2);
        return new CharacterModel(YoungName(grown.Name), grown.Scale * young.Scale, grown.WalkSpeed, grown.Parts, clips, grown.LookPart, grown.Skin)
        {
            Grown = grown, HeadScale = young.HeadScale,
            Body = new CharacterBody(body.Width * young.Scale, body.Height * reach, body.Front * reach, body.Back * young.Scale),
            Npc = grown.Npc with { Young = null, Product = null, Voice = grown.Npc.Voice ?? NpcTraits.VoiceOf(grown.Name) },
        };
    }

    public int PartIndex(string name)
    {
        for (int i = 0; i < Parts.Count; i++)
            if (Parts[i].Name == name) return i;
        return -1;
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Content folder of the character files, and the file that is the player's figure; every other one is an NPC kind.</summary>
    public const string Folder = "Characters", PlayerName = "player";

    /// <summary>
    /// Loads every character from the Characters folders of all content namespaces (a later namespace's file replaces
    /// one with the same name); logs and skips broken files.
    /// </summary>
    public static IReadOnlyDictionary<string, CharacterModel> LoadContent()
    {
        var models = new Dictionary<string, CharacterModel>();
        foreach (var file in ContentFiles())
        {
            try { Put(models, file.Name, Parse(file.ReadText(), file.Name, Path.GetDirectoryName(file.Path))); }
            catch (Exception e) when (e is FormatException or IOException)
            {
                Console.Error.WriteLine($"[Characters] {e.Message}");
            }
        }
        return models;
    }

    /// <summary>The character files of all namespaces, without the clip libraries beside them.</summary>
    public static IEnumerable<Content.Mods.ContentFile> ContentFiles() => Content.ContentFolders.Files(Folder).Where(file => !file.Relative.Contains('/'));

    private static void Put(Dictionary<string, CharacterModel> models, string name, CharacterModel model)
    {
        models[name] = model;
        if (model.Young is { } young) models[young.Name] = young;
    }

    /// <summary>The models that are NPCs, by name, the young ones too.</summary>
    public static IReadOnlyList<CharacterModel> NpcKinds(IReadOnlyDictionary<string, CharacterModel> models) =>
        models.Where(m => m.Key != PlayerName).OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => m.Value).ToList();

    /// <summary>Loads every *.json file in <paramref name="directory"/>, keyed by file name without extension.</summary>
    public static Dictionary<string, CharacterModel> LoadDirectory(string directory)
    {
        var models = new Dictionary<string, CharacterModel>(StringComparer.Ordinal);
        if (!Directory.Exists(directory)) return models;
        foreach (string path in Directory.GetFiles(directory, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(path);
            Put(models, name, Parse(File.ReadAllText(path), name, directory));
        }
        return models;
    }

    /// <summary>Parses and checks a character file; throws <see cref="FormatException"/> naming the problem.</summary>
    /// <param name="directory">Folder that a "mesh" file name is relative to.</param>
    public static CharacterModel Parse(string json, string name, string? directory = null)
    {
        CharacterFile file;
        try { file = JsonSerializer.Deserialize<CharacterFile>(json, Options) ?? throw new FormatException("empty file"); }
        catch (JsonException e) { throw new FormatException($"Character '{name}': {e.Message}", e); }
        try { return Build(file, name, directory); }
        catch (FormatException e) { throw new FormatException($"Character '{name}': {e.Message}", e); }
    }

    private static CharacterModel Build(CharacterFile file, string name, string? directory)
    {
        GltfMesh? skin = null;
        if (file.Mesh != null)
        {
            // A welded mesh from a .glb: its armature is the part tree, so "parts" must not be given as well.
            if (file.Parts is { Count: > 0 }) throw new FormatException("give either \"mesh\" or \"parts\", not both");
            string path = Path.Combine(directory ?? ".", file.Mesh);
            if (!File.Exists(path)) throw new FormatException($"mesh file '{file.Mesh}' not found");
            skin = GltfMesh.Load(path);
            if (skin.JointNames.Length > MaxParts) throw new FormatException($"the armature has {skin.JointNames.Length} bones; at most {MaxParts} are allowed");
            file.Parts = skin.JointNames.Select((n, j) => new PartFile
            {
                Name = n,
                Parent = skin.JointParents[j] >= 0 ? skin.JointNames[skin.JointParents[j]] : null,
                Pivot = ToArray(skin.JointRestPositions[j] - (skin.JointParents[j] >= 0 ? skin.JointRestPositions[skin.JointParents[j]] : Vector3.Zero)),
            }).ToList();
        }
        if (file.Parts is not { Count: > 0 }) throw new FormatException("needs at least one part");
        if (file.Parts.Count > MaxParts) throw new FormatException($"has {file.Parts.Count} parts; at most {MaxParts} are allowed");
        var parts = new List<CharacterPart>();
        for (int i = 0; i < file.Parts.Count; i++)
        {
            var p = file.Parts[i];
            if (string.IsNullOrWhiteSpace(p.Name)) throw new FormatException($"part {i} needs a name");
            if (parts.Any(q => q.Name == p.Name)) throw new FormatException($"part '{p.Name}' appears twice");
            int parent = -1;
            if (p.Parent != null)
            {
                parent = parts.FindIndex(q => q.Name == p.Parent);
                if (parent < 0) throw new FormatException($"part '{p.Name}': parent '{p.Parent}' must be listed before it");
            }
            var defaultColor = p.Color != null ? ParseColor(p.Color) : new Vector3(0.8f);
            bool smooth = file.Smooth ?? true;
            var shapes = (p.Shapes ?? []).Select((s, n) => BuildShape(s, defaultColor, smooth, $"part '{p.Name}' shape {n}")).ToList();
            parts.Add(new CharacterPart(p.Name, parent, Vec(p.Pivot, Vector3.Zero, $"part '{p.Name}' pivot"), shapes));
        }

        var clips = new Dictionary<string, CharacterClip>(StringComparer.Ordinal);
        // Shared clip libraries first (Clips/<name>.json next to the character), so the character's own clips win.
        foreach (string library in file.SharedClips ?? [])
            foreach (var (clipName, c) in LoadClipLibrary(library, directory))
                clips[clipName] = BuildClip(clipName, c, parts, skipUnknownParts: true);
        foreach (var (clipName, c) in file.Clips ?? [])
            clips[clipName] = BuildClip(clipName, c, parts, skipUnknownParts: false);

        int look = file.LookPart == null ? -1 : parts.FindIndex(q => q.Name == file.LookPart);
        if (file.LookPart != null && look < 0) throw new FormatException($"lookPart '{file.LookPart}' is not a part");
        float scale = file.Scale is > 0 ? file.Scale.Value : 1;
        float walk = file.WalkSpeed is > 0 ? file.WalkSpeed.Value : 1.5f;
        var model = new CharacterModel(file.Name ?? name, scale, walk, parts, clips, look, skin) { Npc = Traits(file.Npc), Body = BodyOf(file.Body) };
        if (model.Npc.Young is { } young) model.Young = YoungOf(model, young);
        return model;
    }

    /// <summary>Folder (inside the characters folder) with the shared clip libraries named by "sharedClips".</summary>
    public const string ClipLibraryFolder = "Clips";

    // A clip library is a JSON object of named clips, like a character's "clips" block.
    private static Dictionary<string, ClipFile> LoadClipLibrary(string library, string? directory)
    {
        if (string.IsNullOrWhiteSpace(library) || library.IndexOfAny(['/', '\\', '.']) >= 0)
            throw new FormatException($"shared clip library '{library}' must be a plain file name without extension");
        string path = Path.Combine(directory ?? ".", ClipLibraryFolder, library + ".json");
        if (!File.Exists(path)) throw new FormatException($"shared clip library '{library}' not found ({ClipLibraryFolder}/{library}.json)");
        try { return JsonSerializer.Deserialize<Dictionary<string, ClipFile>>(Content.ContentFolders.Of().ReadText(path), Options) ?? []; }
        catch (JsonException e) { throw new FormatException($"shared clip library '{library}': {e.Message}", e); }
    }

    // Library clips skip parts the character does not have (a robed figure has no thighs), its own clips must not.
    private static CharacterClip BuildClip(string clipName, ClipFile c, List<CharacterPart> parts, bool skipUnknownParts)
    {
        if (!(c.Length > 0)) throw new FormatException($"clip '{clipName}' needs a length > 0");
        var tracks = new CharacterTrack?[parts.Count];
        foreach (var (partName, keys) in c.Keys ?? [])
        {
            int index = parts.FindIndex(q => q.Name == partName);
            if (index < 0)
            {
                if (skipUnknownParts) continue;
                throw new FormatException($"clip '{clipName}' animates unknown part '{partName}'");
            }
            if (keys is not { Count: > 0 }) continue;
            var frames = keys.Select(k => new CharacterKey(
                    Math.Clamp(k.Time, 0, c.Length),
                    Vec(k.Rotate, Vector3.Zero, $"clip '{clipName}' rotate"),
                    Vec(k.Move, Vector3.Zero, $"clip '{clipName}' move")))
                .OrderBy(k => k.Time).ToArray();
            tracks[index] = new CharacterTrack(frames);
        }
        return new CharacterClip(clipName, c.Length, c.Loop ?? true, Math.Max(0, c.Fps), Math.Max(0, c.Speed), tracks);
    }

    private static CharacterBody BodyOf(BodyFile? body)
    {
        if (body == null) return CharacterBody.Person;
        float width = body.Width ?? CharacterBody.Person.Width, height = body.Height ?? CharacterBody.Person.Height;
        // NPCs appear in the middle of a block with two free cells above the ground.
        if (width is not (> 0 and < 1)) throw new FormatException("body width must be above 0 and below 1");
        if (height is not (> 0 and < 2)) throw new FormatException("body height must be above 0 and below 2");
        float front = body.Front ?? width / 2, back = body.Back ?? width / 2;
        if (!(front >= width / 2 && back >= width / 2)) throw new FormatException("body front and back must be at least half the width");
        return new CharacterBody(width, height, front, back);
    }

    private static NpcTraits Traits(NpcFile? npc)
    {
        if (npc == null) return NpcTraits.Default;
        if (npc.Weight is <= 0) throw new FormatException("npc weight must be above 0");
        if (npc.HomeRadius is <= 0) throw new FormatException("npc homeRadius must be above 0");
        if (npc.Herd is < 1 or > NpcPopulation.MaxHerd) throw new FormatException($"npc herd must be 1 to {NpcPopulation.MaxHerd}");
        var biomes = (npc.Biomes ?? []).Select(b => Enum.TryParse<Terrain.Generation.Biome>(b, ignoreCase: true, out var biome)
            ? biome : throw new FormatException($"unknown npc biome '{b}' (one of {string.Join(", ", Enum.GetNames<Terrain.Generation.Biome>())})")).ToArray();
        var time = npc.Time == null ? NpcTime.Any : Enum.TryParse<NpcTime>(npc.Time, ignoreCase: true, out var t)
            ? t : throw new FormatException($"npc time must be any, day or night, not '{npc.Time}'");
        return new NpcTraits
        {
            Weight = npc.Weight ?? 1, Biomes = biomes, Habitat = npc.Habitat?.Checked(), Time = time,
            HomeRadius = npc.HomeRadius ?? NpcTraits.Default.HomeRadius, Voice = npc.Voice, Animal = npc.Animal ?? false, Resident = npc.Resident ?? false, Herd = npc.Herd ?? 1,
            Young = npc.Young == null ? null : YoungTraitsOf(npc.Young),
            Trades = [.. (npc.Trades ?? []).Select(Trade)],
            Product = npc.Product == null ? null : Product(npc.Product, npc.Animal ?? false),
            Errands = [.. (npc.Errands ?? []).Select(Trade)],
        };
    }

    private static NpcProduct Product(ProductFile product, bool animal)
    {
        if (!animal || string.IsNullOrWhiteSpace(product.Block) || !(product.Seconds > 0))
            throw new FormatException("an npc product needs an animal, a block and seconds above 0");
        static string? Name(string? block) => string.IsNullOrWhiteSpace(block) ? null : block.Trim().ToLowerInvariant();
        var made = new NpcProduct(Name(product.Block)!, product.Seconds, Name(product.Into), Name(product.With), product.Count);
        if (made is { Into: not null, With: not null } || made.Count < 1 || made.Count > 1 && made.With == null)
            throw new FormatException("an npc product has either into or with, and a count above 1 only with the latter");
        return made;
    }

    private static YoungTraits YoungTraitsOf(YoungFile young)
    {
        if (young.Scale is not (> 0 and < 1)) throw new FormatException("npc young scale must be above 0 and below 1");
        if (young.Head is not (>= 1 and <= 2)) throw new FormatException("npc young head must be 1 to 2");
        if (!(young.Grows > 0)) throw new FormatException("npc young grows must be above 0");
        return new YoungTraits(young.Scale, young.Head, young.Grows);
    }

    private static Player.RecipeDefinition Trade(TradeFile trade)
    {
        if (string.IsNullOrWhiteSpace(trade.Gives) || trade.Count < 1 || trade.Wants is not { Count: > 0 } wants || wants.Values.Any(w => w < 1))
            throw new FormatException("an npc trade or errand needs gives, a count above 0 and wants");
        return new(trade.Gives.Trim().ToLowerInvariant(), trade.Count, wants.Select(w => (w.Key.Trim().ToLowerInvariant(), w.Value)).ToArray());
    }

    private static float[] ToArray(Vector3 v) => [v.X, v.Y, v.Z];

    private static CharacterShape BuildShape(ShapeFile s, Vector3 defaultColor, bool smoothModel, string where)
    {
        var color = s.Color != null ? ParseColor(s.Color) : defaultColor;
        var look = new ShapeLook(color, s.ColorTo != null ? ParseColor(s.ColorTo) : color, s.Smooth ?? smoothModel, s.DoubleSided);
        float arc = s.Arc ?? 360;
        if (!(arc > 0 && arc <= 360)) throw new FormatException($"{where}: arc must be in (0, 360]");
        switch (s.Type?.ToLowerInvariant())
        {
            case "prism":
            case "cone":
            {
                var radii = s.Radius ?? throw new FormatException($"{where}: {s.Type} needs a radius");
                if (radii.Length == 0 || radii.Any(r => r < 0 || !float.IsFinite(r))) throw new FormatException($"{where}: radius values must be >= 0");
                if (s.Type!.Equals("cone", StringComparison.OrdinalIgnoreCase)) radii = [.. radii, 0];
                else if (radii.Length == 1) radii = [radii[0], radii[0]];
                Vector3[]? centers = null;
                if (s.Centers != null)
                {
                    // A bent lathe: one centre per ring instead of even spacing from "from" to "to".
                    centers = s.Centers.Select(c => Vec(c, null, where + " centers")).ToArray();
                    if (centers.Length != radii.Length) throw new FormatException($"{where}: needs as many centers as radius values ({radii.Length})");
                }
                var from = centers?[0] ?? Vec(s.From, null, where + " from");
                var to = centers?[^1] ?? Vec(s.To, null, where + " to");
                int sides = s.Sides is { } n ? n : 6;
                if (sides is < 3 or > 24) throw new FormatException($"{where}: sides must be 3..24");
                if (Vector3.DistanceSquared(from, to) < 1e-8f) throw new FormatException($"{where}: from and to are the same point");
                return new PrismShape(look, from, to, radii, sides, s.Squash is > 0 ? s.Squash.Value : 1, s.Twist, arc, centers);
            }
            case "ball":
            {
                var center = Vec(s.Center, Vector3.Zero, where + " center");
                var r = s.Radius ?? throw new FormatException($"{where}: ball needs a radius");
                var radius = r.Length switch
                {
                    1 => new Vector3(r[0]),
                    3 => new Vector3(r[0], r[1], r[2]),
                    _ => throw new FormatException($"{where}: ball radius is one number or [x, y, z]")
                };
                int segments = s.Sides is { } n ? n : 6, rings = s.Rings is { } m ? m : 3;
                if (segments is < 3 or > 24 || rings is < 1 or > 16) throw new FormatException($"{where}: ball needs sides 3..24 and rings 1..16");
                float cut = s.Cut ?? 180;
                if (!(cut > 0 && cut <= 180)) throw new FormatException($"{where}: cut must be in (0, 180]");
                return new BallShape(look, center, radius, segments, rings, arc, cut, s.Twist);
            }
            case "box":
                return new BoxShape(look with { Smooth = false }, Vec(s.From, null, where + " from"), Vec(s.To, null, where + " to"));
            case "mesh":
            {
                if (s.Vertices is not { Count: >= 3 } || s.Triangles is not { Count: >= 1 })
                    throw new FormatException($"{where}: mesh needs vertices and triangles");
                var vertices = s.Vertices.Select(v => Vec(v, null, where + " vertex")).ToArray();
                var triangles = new List<int>();
                foreach (var t in s.Triangles)
                {
                    if (t.Length != 3 || t.Any(i => i < 0 || i >= vertices.Length))
                        throw new FormatException($"{where}: each triangle is three vertex indices");
                    triangles.AddRange(t);
                }
                return new MeshShape(look, vertices, triangles.ToArray());
            }
            default:
                throw new FormatException($"{where}: unknown type '{s.Type}' (prism, cone, ball, box or mesh)");
        }
    }

    private static Vector3 Vec(float[]? v, Vector3? fallback, string where)
    {
        if (v == null) return fallback ?? throw new FormatException($"{where} is missing");
        if (v.Length != 3) throw new FormatException($"{where} needs three numbers");
        return new Vector3(v[0], v[1], v[2]);
    }

    /// <summary>Parses "#rgb" or "#rrggbb".</summary>
    public static Vector3 ParseColor(string text)
    {
        string hex = text.TrimStart('#');
        if (hex.Length == 3) hex = string.Concat(hex.Select(c => $"{c}{c}"));
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            throw new FormatException($"color '{text}' is not #rrggbb");
        return new Vector3((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255) / 255f;
    }

    // File layout, kept separate from the checked runtime types above.
    private sealed class CharacterFile
    {
        public string? Name { get; set; }
        public float? Scale { get; set; }
        public float? WalkSpeed { get; set; }
        public string? LookPart { get; set; }
        public string? Mesh { get; set; }
        public bool? Smooth { get; set; }
        public List<PartFile>? Parts { get; set; }
        public Dictionary<string, ClipFile>? Clips { get; set; }
        public List<string>? SharedClips { get; set; }
        public NpcFile? Npc { get; set; }
        public BodyFile? Body { get; set; }
    }

    private sealed class BodyFile
    {
        public float? Width { get; set; }
        public float? Height { get; set; }
        public float? Front { get; set; }
        public float? Back { get; set; }
    }

    private sealed class NpcFile
    {
        public float? Weight { get; set; }
        public List<string>? Biomes { get; set; }
        public Terrain.Planet.Habitat? Habitat { get; set; }
        public string? Time { get; set; }
        public float? HomeRadius { get; set; }
        public bool? Animal { get; set; }
        public bool? Resident { get; set; }
        public int? Herd { get; set; }
        public string? Voice { get; set; }
        public List<TradeFile>? Trades { get; set; }
        public List<TradeFile>? Errands { get; set; }
        public YoungFile? Young { get; set; }
        public ProductFile? Product { get; set; }
    }

    private sealed class ProductFile
    {
        public string? Block { get; set; }
        public float Seconds { get; set; }
        public string? Into { get; set; }
        public string? With { get; set; }
        public int Count { get; set; } = 1;
    }

    private sealed class YoungFile
    {
        public float Scale { get; set; } = 0.5f;
        public float Head { get; set; } = 1.3f;
        public float Grows { get; set; } = 1200;
    }

    private sealed class TradeFile
    {
        public string? Gives { get; set; }
        public int Count { get; set; } = 1;
        public Dictionary<string, int>? Wants { get; set; }
    }

    private sealed class PartFile
    {
        public string Name { get; set; } = "";
        public string? Parent { get; set; }
        public float[]? Pivot { get; set; }
        public string? Color { get; set; }
        public List<ShapeFile>? Shapes { get; set; }
    }

    private sealed class ShapeFile
    {
        public string? Type { get; set; }
        public string? Color { get; set; }
        public float[]? From { get; set; }
        public float[]? To { get; set; }
        public float[]? Center { get; set; }
        [JsonConverter(typeof(NumberOrArrayConverter))]
        public float[]? Radius { get; set; }
        public int? Sides { get; set; }
        public int? Rings { get; set; }
        public float? Squash { get; set; }
        public float Twist { get; set; }
        public float? Arc { get; set; }
        public float? Cut { get; set; }
        public bool? Smooth { get; set; }
        public bool DoubleSided { get; set; }
        public string? ColorTo { get; set; }
        public List<float[]>? Centers { get; set; }
        public List<float[]>? Vertices { get; set; }
        public List<int[]>? Triangles { get; set; }
    }

    private sealed class ClipFile
    {
        public float Length { get; set; }
        public bool? Loop { get; set; }
        public float Fps { get; set; }
        public float Speed { get; set; }
        public Dictionary<string, List<KeyFile>>? Keys { get; set; }
    }

    private sealed class KeyFile
    {
        public float Time { get; set; }
        public float[]? Rotate { get; set; }
        public float[]? Move { get; set; }
    }

    /// <summary>Reads "radius": 0.2 as well as "radius": [0.2, 0.1].</summary>
    private sealed class NumberOrArrayConverter : JsonConverter<float[]>
    {
        public override float[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Number ? [reader.GetSingle()] : JsonSerializer.Deserialize<float[]>(ref reader, options);

        public override void Write(Utf8JsonWriter writer, float[] value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
    }
}

/// <summary>A rigid piece of a character. <see cref="Pivot"/> is relative to the parent's pivot (or the feet for a root part);
/// the part turns around its pivot and its shapes are given relative to it.</summary>
public sealed record CharacterPart(string Name, int Parent, Vector3 Pivot, IReadOnlyList<CharacterShape> Shapes);

/// <summary>Surface settings shared by all shapes. <see cref="ColorTo"/> is the color at a prism's far end (or a ball's bottom):
/// a vertex-color gradient. Smooth shapes share normals across edges flatter than <see cref="CharacterMesh.CreaseDegrees"/>.</summary>
public readonly record struct ShapeLook(Vector3 Color, Vector3 ColorTo, bool Smooth, bool DoubleSided);

public abstract record CharacterShape(ShapeLook Look);
/// <summary>A lathe from <see cref="From"/> to <see cref="To"/>: rings evenly spaced along the axis with the given radii
/// (two radii make a tapered prism, a final 0 a cone, more shape calves, torsos and necks). <see cref="Squash"/> scales the
/// cross-section front to back, <see cref="Twist"/> turns it, <see cref="Arc"/> below 360 leaves it open (hair, collars).
/// <see cref="Centers"/>, when set, places each ring (faces, ponytails, bent limbs); the cross-section stays square to From-To.</summary>
public sealed record PrismShape(ShapeLook Look, Vector3 From, Vector3 To, float[] Radii, int Sides, float Squash, float Twist, float Arc,
    Vector3[]? Centers = null) : CharacterShape(Look);
/// <summary>A faceted ellipsoid with <see cref="Segments"/> around and <see cref="Rings"/> from the top down to
/// <see cref="Cut"/> degrees (180 = whole ball; less leaves the bottom open, e.g. a hair cap). <see cref="Arc"/> limits it around.</summary>
public sealed record BallShape(ShapeLook Look, Vector3 Center, Vector3 Radius, int Segments, int Rings, float Arc, float Cut, float Twist) : CharacterShape(Look);
public sealed record BoxShape(ShapeLook Look, Vector3 From, Vector3 To) : CharacterShape(Look);
/// <summary>Hand-made triangles, counter-clockwise seen from outside.</summary>
public sealed record MeshShape(ShapeLook Look, Vector3[] Vertices, int[] Triangles) : CharacterShape(Look);

/// <summary>A keyframe: rotation in degrees (x = pitch, y = yaw, z = roll) and an offset from the pivot.</summary>
public readonly record struct CharacterKey(float Time, Vector3 Rotate, Vector3 Move);

/// <summary>Keyframes of one part, sorted by time.</summary>
public sealed class CharacterTrack(CharacterKey[] keys)
{
    public IReadOnlyList<CharacterKey> Keys => keys;

    /// <summary>Linear interpolation; a looping clip blends the last key back into the first.</summary>
    public (Vector3 Rotate, Vector3 Move) Sample(float time, float length, bool loop)
    {
        if (keys.Length == 1 || time <= keys[0].Time && !loop) return (keys[0].Rotate, keys[0].Move);
        for (int i = 0; i < keys.Length - 1; i++)
        {
            if (time < keys[i + 1].Time)
            {
                if (time < keys[i].Time) break; // Before the first key of a loop: wrap from the last.
                float t = (time - keys[i].Time) / Math.Max(1e-6f, keys[i + 1].Time - keys[i].Time);
                return (Vector3.Lerp(keys[i].Rotate, keys[i + 1].Rotate, t), Vector3.Lerp(keys[i].Move, keys[i + 1].Move, t));
            }
        }
        var last = keys[^1];
        if (!loop) return (last.Rotate, last.Move);
        var first = keys[0];
        float span = length - last.Time + first.Time;
        float into = time >= last.Time ? time - last.Time : time + length - last.Time;
        float w = span > 1e-6f ? Math.Clamp(into / span, 0, 1) : 0;
        return (Vector3.Lerp(last.Rotate, first.Rotate, w), Vector3.Lerp(last.Move, first.Move, w));
    }
}

/// <summary>
/// A keyframe animation. <see cref="Fps"/> above 0 snaps time to that many poses per second for a choppy retro look.
/// <see cref="Speed"/> above 0 is the movement speed (blocks/s) the clip was made for; playback then scales with the actual speed.
/// </summary>
public sealed class CharacterClip(string name, float length, bool loop, float fps, float speed, CharacterTrack?[] tracks)
{
    public string Name => name;
    public float Length => length;
    public bool Loop => loop;
    public float Fps => fps;
    public float Speed => speed;
    /// <summary>One entry per model part; null leaves the part at rest.</summary>
    public IReadOnlyList<CharacterTrack?> Tracks => tracks;

    /// <summary>The same movement for a figure that walks at another speed.</summary>
    public CharacterClip WithSpeed(float speed) => new(name, length, loop, fps, speed, tracks);
}
