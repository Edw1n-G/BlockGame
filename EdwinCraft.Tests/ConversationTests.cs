using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

public class ConversationTests
{
    private static readonly Dictionary<string, CharacterModel> People = CharacterModel
        .LoadDirectory(Path.Combine(AppContext.BaseDirectory, "Content", "Core", "Characters")).Values
        .Where(m => m.Name != CharacterModel.PlayerName && !m.Npc.Animal).ToDictionary(m => m.Name);

    private static Npc Person(string kind, Vector3 feet = default) => new(People[kind], feet, (_, y, _) => y < 0, (_, _, _) => false, new Random(1));

    [Fact]
    public void EveryoneHasANameLinesAndTradesWithRealBlocks()
    {
        using var session = new EngineSession(new GameSettings());
        Assert.NotEmpty(People);
        foreach (var model in People.Values)
        {
            Assert.Contains(SmallTalk.NameKey(model.Name), UiText.All.Keys);
            Assert.NotNull(SmallTalk.Pick(model, false, false, false, UiText.All.ContainsKey, new Random(1)));
            Assert.NotEmpty(model.Npc.Trades);
            Assert.Equal(model.Npc.Trades.Count, Crafting.Resolve(model.Npc.Trades, n => session.BlockRegistry.TryGetBlockId(n, out ushort id) ? id : null).Count);
        }
    }

    [Fact]
    public void NobodyGetsRichByTradingInCircles()
    {
        // If every block can have a price at which no trade or recipe gives more than it takes, no circle wins anything.
        var deals = Crafting.Definitions.Concat(People.Values.SelectMany(m => m.Npc.Trades)).ToList();
        var price = deals.SelectMany(d => d.Inputs.Select(i => i.Block).Append(d.Output)).Distinct().ToDictionary(b => b, _ => 1.0);
        bool changed = true;
        for (int round = 0; changed && round < 100; round++)
        {
            changed = false;
            foreach (var (output, count, inputs, _) in deals)
            {
                double worth = inputs.Sum(i => i.Count * price[i.Block]) / count;
                if (worth >= price[output] - 1e-9) continue;
                price[output] = worth;
                changed = true;
            }
        }
        Assert.False(changed, "still falling: " + string.Join(", ", price.OrderBy(p => p.Value).Take(8)));
    }

    [Fact]
    public void LinesFitTheOccasion_AndAreNotRepeated()
    {
        var random = new Random(4);
        HashSet<string?> Lines(string kind, bool hurt, bool night, bool rain) =>
            [.. Enumerable.Range(0, 100).Select(_ => SmallTalk.Pick(People[kind], hurt, night, rain, UiText.All.ContainsKey, random))];
        Assert.All(Lines("villager", true, true, true), l => Assert.StartsWith("npc.any.hurt.", l));
        Assert.All(Lines("villager", false, false, false), l => Assert.StartsWith("npc.villager.", l));
        Assert.Contains("npc.any.night.0", Lines("villager", false, true, false));
        Assert.Contains("npc.any.rain.0", Lines("witch", false, false, true));
        // Nobody who has no house speaks of it.
        Assert.All(Lines("vampire", false, true, true), l => Assert.StartsWith("npc.vampire.", l));
        string? last = null;
        for (int i = 0; i < 100; i++)
        {
            string? next = SmallTalk.Pick(People["witch"], false, false, false, UiText.All.ContainsKey, random, last);
            Assert.NotEqual(last, next);
            last = next;
        }
    }

    [Fact]
    public void TalkingOpensTheTrades_ButNotWithSomeoneWhoWasHit()
    {
        using var session = new EngineSession(new GameSettings());
        var talks = new Conversations(session.BlockRegistry, () => false, () => false);
        int opened = 0;
        talks.Opened += () => opened++;
        var villager = Person("villager");
        talks.UseOf(villager)!(true);
        Assert.Equal(1, opened);
        Assert.Equal(People["villager"].Npc.Trades.Count, talks.Open!.Trades.Count);
        string line = talks.Open.Line;
        talks.Open.GoOn();
        Assert.NotEqual(line, talks.Open.Line);

        villager.Hit(new Vector3(1, 0, 0), 1);
        talks.UseOf(villager)!(true);
        Assert.Empty(talks.Open.Trades);
        for (float t = 0; t < Npc.RecoverSeconds + 1; t += 1 / 60f) villager.Update(1 / 60f);
        talks.UseOf(villager)!(true);
        Assert.NotEmpty(talks.Open.Trades);
        talks.Close();
        Assert.Null(talks.Open);
    }

    [Fact]
    public void EveryResidentHasErrandsWithRealBlocksAndTexts()
    {
        using var session = new EngineSession(new GameSettings());
        foreach (var model in People.Values.Where(m => m.Npc.Resident))
        {
            Assert.NotEmpty(model.Npc.Errands);
            Assert.Equal(model.Npc.Errands.Count, Crafting.Resolve(model.Npc.Errands, n => session.BlockRegistry.TryGetBlockId(n, out ushort id) ? id : null).Count);
            Assert.All(Enumerable.Range(0, model.Npc.Errands.Count), i => Assert.Contains(SmallTalk.ErrandKey(model.Name, i), UiText.All.Keys));
        }
        Assert.Contains(SmallTalk.Thanks + ".0", UiText.All.Keys);
    }

    [Fact]
    public void ErrandsChangeWithTheDay_AndADoneOneStaysDoneInTheSave()
    {
        var errands = new Errands();
        var asked = Enumerable.Range(0, 3000).Select(d => errands.For(77, 4, d)).ToList();
        Assert.InRange(asked.Count(a => a == null), 850, 1150);
        for (int i = 0; i < 4; i++) Assert.InRange(asked.Count(a => a == i), 350, 650);
        Assert.Null(errands.For(77, 0, 5));

        long day = asked.FindIndex(a => a != null);
        errands.Complete(77, day);
        Assert.Null(errands.For(77, 4, day));
        long next = asked.FindIndex((int)day + 1, a => a != null);
        Assert.Equal(asked[(int)next], errands.For(77, 4, next));

        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            errands.Save(file, day);
            Assert.Null(Errands.Load(file).For(77, 4, day));
            File.WriteAllText(file, "{");
            Assert.Throws<InvalidDataException>(() => Errands.Load(file));
        }
        finally { File.Delete(file); }
        Assert.NotNull(Errands.Load(file).For(77, 4, day));
    }

    [Fact]
    public void AResidentAsksForAFavour_AndThanksForIt()
    {
        using var session = new EngineSession(new GameSettings());
        long day = 0;
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var talks = new Conversations(session.BlockRegistry, () => false, () => false, () => day, folder);
            var resident = Person("villager");
            talks.UseOf(resident)!(true);
            Assert.Null(talks.Open!.Errand); // A wanderer has none.
            resident.House = new Residence(77, default, default, default);
            for (; talks.Open.Errand == null; day++) talks.UseOf(resident)!(true);
            day--;
            talks.Open.Errand.Done();
            Assert.Null(talks.Open.Errand);
            Assert.Contains(talks.Open.Line, UiText.All.Where(t => t.Key.StartsWith(SmallTalk.Thanks)).Select(t => t.Value));
            talks.UseOf(resident)!(true);
            Assert.Null(talks.Open.Errand);
            talks.Save();
            talks = new Conversations(session.BlockRegistry, () => false, () => false, () => day, folder);
            talks.UseOf(resident)!(true);
            Assert.Null(talks.Open!.Errand);

            // The one a server moves asks for the same, once the server has said where they live.
            talks = new Conversations(session.BlockRegistry, () => false, () => false, () => day);
            var state = new NpcState(5, "villager", default, 0, NpcAction.Idle, Npc.MaxHealth, false);
            var shared = new RemoteNpc(People["villager"], state);
            talks.UseOf(shared)!(true);
            Assert.Null(talks.Open!.Errand);
            shared.Follow(state with { House = 77 });
            talks.UseOf(shared)!(true);
            Assert.NotNull(talks.Open!.Errand);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void PeopleStopAndLookAtAPlayerWhoComesNear_ThenGoOn()
    {
        var population = new NpcPopulation([People["villager"]], (_, y, _) => y < 0, (_, _, _) => false, (_, y, _) => y < 0, new Random(5)) { MaxCount = 1 };
        while (population.Npcs.Count == 0) population.Update(1, Vector3.Zero);
        var npc = population.Npcs[0];
        var player = npc.Body.Position + new Vector3(2, 0, 0);
        for (int i = 0; i < 90; i++)
        {
            population.Update(1 / 60f, player);
            npc.Update(1 / 60f);
        }
        var to = player - npc.Body.Position;
        Assert.True(MathF.Abs(Npc.AngleDifference(npc.Yaw, CharacterAnimator.YawOf(to.X, to.Z))) < 0.2f);
        Assert.Equal(NpcAction.Talk, npc.Action);
        bool walked = false;
        for (int i = 0; i < 60 * 15; i++)
        {
            population.Update(1 / 60f, player);
            npc.Update(1 / 60f);
            walked |= npc.Walking;
        }
        Assert.True(walked);
    }
}
