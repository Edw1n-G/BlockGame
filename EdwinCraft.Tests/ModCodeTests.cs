using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using EdwinCraft.Server;
using EdwinCraft.Systems;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

/// <summary>Mods with C#: the examples of docs/mods-examples, loaded like the game and the server do it.</summary>
public sealed class ModCodeTests : IDisposable
{
    private readonly string _mods = Directory.CreateTempSubdirectory("mods-").FullName;
    public void Dispose() => Directory.Delete(_mods, recursive: true);

    private static string Examples => Path.Combine(AppContext.BaseDirectory, "ExampleMods");

    private static ModSet Load(string folder, bool server = false) => ModSet.Load(ContentFolders.Root, new ModOptions(folder, DedicatedServer: server),
        content => ContentFolders.Using(content, () => ContentCheck.Run(content)));

    private void Mod(string id, string more, string? code = null)
    {
        Directory.CreateDirectory(Path.Combine(_mods, id));
        File.WriteAllText(Path.Combine(_mods, id, "mod.json"), $$"""{ "id": "{{id}}", "version": "1", {{more}} }""");
        if (code != null) File.Copy(code, Path.Combine(_mods, id, Path.GetFileName(code)));
    }

    [Fact]
    public void FeaturesOfAModComeAfterThoseOfTheGame()
    {
        var set = Load(Examples);
        var feature = GameFeature.All(set)[^1];
        Assert.Equal("miners_log:miners_log", feature.Name);
        Assert.Equal("miners_log", feature.Mod!.Id);
        Assert.Equal(GameFeature.Own.Count + 1, GameFeature.All(set).Count);
        // Reading the list of mods again must not load the code a second time.
        Assert.Same(set.Find("miners_log")!.Code, Load(Examples).Find("miners_log")!.Code);
        // The game's part has no business on a server, and the other way round.
        Assert.Null(set.Find("welcome")!.Code);
        Assert.NotNull(Load(Examples, server: true).Find("welcome")!.Code);
    }

    [Fact]
    public void AModWhoseCodeCannotBeUsedIsLeftOut()
    {
        string server = Path.Combine(Examples, "welcome", "Code", "Welcome.dll");
        Mod("fine", "\"code\": \"Welcome.dll\"", server);
        Mod("missing", "\"code\": \"Nothing.dll\"");
        Mod("needs_it", "\"requires\": { \"missing\": {} }");
        Mod("outside", "\"code\": \"../fine/Welcome.dll\"");
        Mod("text", "\"code\": \"Text.dll\"");
        File.WriteAllText(Path.Combine(_mods, "text", "Text.dll"), "no code");
        var set = Load(_mods);
        ModProblem? ProblemOf(string id) => set.Mods.Single(mod => mod.Id == id).Problem;
        Assert.NotNull(set.Find("fine")!.Code);
        Assert.Contains("missing", ProblemOf("missing")!.Args[0]);
        Assert.Equal(ModProblemKind.NotLoaded, ProblemOf("needs_it")!.Kind);
        Assert.Contains(set.Mods, mod => mod.Problem?.Args[0].Contains("inside the mod's folder") == true);
        Assert.StartsWith("Text.dll", ProblemOf("text")!.Args[0]);
    }

    [Fact]
    public void AModCanUseTheCodeOfAnotherOne()
    {
        string code = Path.Combine(Examples, "welcome", "Code", "Welcome.dll");
        Mod("first", "\"code\": \"Welcome.dll\"", code);
        Mod("second", "\"requires\": { \"first\": {} }, \"code\": \"Own.dll\"");
        File.Copy(Path.Combine(Examples, "miners_log", "Code", "MinersLog.dll"), Path.Combine(_mods, "second", "Own.dll"));
        Mod("stranger", "\"code\": \"Own.dll\"");
        File.Copy(Path.Combine(_mods, "second", "Own.dll"), Path.Combine(_mods, "stranger", "Own.dll"));
        var set = Load(_mods);
        System.Reflection.Assembly From(string id) => System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(set.Find(id)!.Code!)!.LoadFromAssemblyName(new("Welcome"));
        Assert.Same(set.Find("first")!.Code, From("second"));
        Assert.Throws<FileNotFoundException>(() => From("stranger"));
    }

    [Fact]
    public void KeysOfModsStandInTheListOfKeys()
    {
        var actions = ActionCatalog.Read(Load(Examples).Content);
        var key = Assert.Single(actions, info => info.Category == ActionCategory.Mods);
        Assert.Equal(("miners_log:open", Key.B, "miners_log.title"), (key.Id, key.Key, key.Label));
        Assert.False(Enum.IsDefined(key.Action));
        Assert.Equal(key, ActionCatalog.Read(Load(Examples).Content)[^1]);
    }

    [Fact]
    public void KeysChosenForAModThatIsNotLoadedAreKept()
    {
        var bindings = new KeyBindings();
        bindings.Apply(new Dictionary<string, string> { ["gone:dance"] = "K", ["OpenMap"] = "N", ["Nonsense"] = "L" });
        Assert.Equal(new Dictionary<string, string> { ["gone:dance"] = "K", ["OpenMap"] = "N" }, bindings.ToSettings());
    }

    private sealed class Host : IGameHost
    {
        public List<string> Notices { get; } = [];
        public bool Paused => false;
        public void Pause() { }
        public void Resume() { }
        public void ReturnToMenu(LostConnection? lost = null) { }
        public void ShowPage(IUiPage page) { }
        public void ShowNotice(string text) => Notices.Add(text);
        public bool TryShowNotice(string text) => false;
        public void SavePlayer() { }
    }

    private sealed class Clumsy : IGameSystem
    {
        public int Updates, Exits;
        public void Update(float seconds)
        {
            if (++Updates == 2) throw new InvalidOperationException("tripped");
        }
        public void Exit() => Exits++;
    }

    [Fact]
    public void AFeatureOfAModThatFailsIsSwitchedOffAndTheGameGoesOn()
    {
        var host = new Host();
        var systems = new List<IGameSystem>();
        var game = new GameWorld(systems)
        {
            Host = host, Window = null!, Gpu = null!, Engine = null!, Player = null!, Movement = null!, Renderer = null!, Input = null!, Clock = null!, Weather = null!, Particles = null!,
            Characters = null!, Chunks = null!, BiomeAt = null
        };
        var mod = Load(Examples).Find("miners_log")!;
        var clumsy = new Clumsy();
        var chosen = 0;
        var system = new GameFeature("miners_log:clumsy", 1000, false, world =>
        {
            world.AddToPauseMenu(() => "Line", () => chosen++);
            return clumsy;
        }, mod).CreateFor(game)!;
        systems.Add(system);
        Assert.Same(clumsy, game.Find<Clumsy>());
        Assert.Null(game.Running);
        game.PauseEntries[0].Chosen();
        for (int i = 0; i < 3; i++) system.Update(0.1f);
        system.Exit();
        game.PauseEntries[0].Chosen();
        Assert.Equal((2, 1, 1), (clumsy.Updates, clumsy.Exits, chosen));
        Assert.Null(game.Find<Clumsy>());
        Assert.Single(host.Notices);
        Assert.Contains(mod.Warnings, text => text.Contains("tripped"));
        // One that fails at once never comes to life.
        Assert.Null(new GameFeature("miners_log:stillborn", 1000, false, _ => throw new InvalidOperationException("no"), mod).CreateFor(game));
        // A feature of the game itself must not hide its mistakes.
        Assert.Throws<InvalidOperationException>(() => new GameFeature("core:own", 1, false, _ => throw new InvalidOperationException("no")).CreateFor(game));
    }

    [Fact]
    public void AServerModGreetsWhoeverJoins()
    {
        using var server = new DedicatedServer(new ServerOptions { Port = 0, Npcs = false, Bots = 1 }, _ => { });
        var said = new List<string>();
        server.Replication.Chat.Said += (name, text) => said.Add(name + text);
        var features = new ServerFeatures(_ => { });
        features.Start(server, Load(Examples, server: true));
        Assert.True(server.Start());
        for (int i = 0; i < 500 && said.Count == 0; i++)
        {
            server.Update(0.01);
            features.Update(0.01);
            Thread.Sleep(5);
        }
        Assert.Equal(["Welcome, Bot1!"], said);
    }
}
