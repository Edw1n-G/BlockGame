using System.Text.Json;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Engine;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Input;
using EdwinCraft.Player;
using EdwinCraft.Systems;

namespace EdwinCraft.Tests;

[Collection("StaticFacades")]
public sealed class PlayerProgressTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("progress-");
    private static readonly Goal Wood = new("wood", GoalKind.Have, [1, 2], 4), Bed = new("bed", GoalKind.Slept, [3], 1), Meal = new("meal", GoalKind.Eaten, [3], 1);

    public void Dispose() => _root.Delete(recursive: true);

    private IReadOnlyList<Goal> LoadFile(string json)
    {
        Directory.CreateDirectory(Path.Combine(_root.FullName, "Core", "Goals"));
        File.WriteAllText(Path.Combine(_root.FullName, "Core", "Goals", "a.json"), json);
        return Goals.Load(name => name == "core:log" ? (ushort)7 : null, _root.FullName);
    }

    [Fact]
    public void GoalsLeaveOutMissingBlocksAndRejectBrokenEntries()
    {
        var goal = Assert.Single(LoadFile("""
            [ { "id": "a", "kind": "have", "items": ["core:Log", "core:gone"], "count": 3 },
              { "id": "b", "kind": "placed", "items": ["core:gone"] } ]
            """));
        Assert.Equal(("a", GoalKind.Have, 3), (goal.Id, goal.Kind, goal.Count));
        Assert.Equal([7], goal.Items);
        Assert.Throws<InvalidDataException>(() => LoadFile("""[ { "id": "a", "items": [] } ]"""));
        Assert.Throws<InvalidDataException>(() => LoadFile("""[ { "id": "a", "kind": "placed", "items": ["core:log"], "count": 2 } ]"""));
        Assert.Throws<InvalidDataException>(() => LoadFile("""[ { "id": "a", "items": ["core:log"] }, { "id": "a", "items": ["core:log"] } ]"""));
        Assert.Throws<InvalidDataException>(() => LoadFile("""[ { "id": "a", "kind": "dance", "items": ["core:log"] } ]"""));
    }

    [Fact]
    public void EveryShippedGoalHasTextsAndTheFirstOnesExist()
    {
        // Every name counts as known, so goals waiting for blocks that are not there yet are checked, too.
        ushort id = 0;
        var all = Goals.Load(_ => ++id);
        var texts = UiText.ReadTable(UiText.DefaultLanguage);
        Assert.Empty(all.SelectMany(goal => new[] { goal.TitleKey, goal.HintKey }).Where(key => !texts.ContainsKey(key)));
        using var session = new EngineSession(new GameSettings());
        Assert.Equal(all.Take(16).Select(goal => goal.Id), Goals.Load(session.BlockRegistry).Take(16).Select(goal => goal.Id));
    }

    [Fact]
    public void AGoalIsReachedOnceAndStaysReached()
    {
        var progress = new PlayerProgress([Wood, Bed, Meal]);
        var inventory = new Inventory();
        inventory.Add(1, 3);
        Assert.Empty(progress.Look(inventory));
        Assert.Equal(3, PlayerProgress.Carried(Wood, inventory));
        inventory.Add(2, 5); // Both kinds count together.
        Assert.Equal([Wood], progress.Look(inventory));
        Assert.Equal(4, PlayerProgress.Carried(Wood, inventory));
        Assert.Empty(progress.Look(inventory));
        inventory.TryTake(2, 5);
        Assert.True(progress.IsReached(Wood));
        Assert.Equal(Bed, progress.Next);

        Assert.Empty(progress.Did(GoalKind.Slept, 1));
        Assert.Equal([Meal], progress.Did(GoalKind.Eaten, 3));
        Assert.Equal([Bed], progress.Did(GoalKind.Slept, 3));
        Assert.Null(progress.Next);
    }

    [Fact]
    public void ProgressSurvivesSavingAlsoForGoalsThatAreMissingNow()
    {
        var progress = new PlayerProgress([Bed], new PlayerStats { PlaySeconds = 90.5, Deaths = 2, Distance = 12 }, ["from_a_mod"]);
        progress.Did(GoalKind.Slept, 3);
        Assert.True(ProgressSave.From(progress).TrySave(_root.FullName));
        var saved = ProgressSave.TryLoad(_root.FullName)!;
        Assert.Equal(["bed", "from_a_mod"], saved.Goals);
        Assert.Equal((90.5, 2L, 12.0), (saved.Stats!.PlaySeconds, saved.Stats.Deaths, saved.Stats.Distance));
        Assert.True(new PlayerProgress([Bed], saved.Stats, saved.Goals).IsReached(Bed));

        File.WriteAllText(Path.Combine(_root.FullName, ProgressSave.FileName), "{ broken");
        Assert.Null(ProgressSave.TryLoad(_root.FullName));
    }

    [Fact]
    public void ARespawnIsNoWay()
    {
        var stats = new PlayerStats();
        stats.AddStep(3, 4);
        stats.AddStep(300, 0);
        Assert.Equal(5, stats.Distance);
    }

    [Fact]
    public void TheTrackerCountsOnlyWalkingAndTellsOneThingAtATime()
    {
        using var session = new EngineSession(new GameSettings());
        var player = new PlayerCharacter(new(0, 200, 0), new InputManager(), session.World, session.Physics, session.Rules);
        var shown = new List<string>();
        bool free = true;
        var tracker = new ProgressTracker(player, session.BlockRegistry, _root.FullName, text =>
        {
            if (free) shown.Add(text);
            return free;
        });
        if (player.IsWalking) player.ToggleWalkMode();
        player.Inventory.Add(session.BlockRegistry.GetBlockId("core:tree_log"), 4);
        player.RaiseBlockBroken(default, 1);
        tracker.Tick(1);
        Assert.Equal((1.0, 0L), (tracker.Progress.Stats.PlaySeconds, tracker.Progress.Stats.BlocksBroken));
        Assert.Empty(tracker.Progress.ReachedIds);

        player.ToggleWalkMode();
        player.RaiseBlockBroken(default, 1);
        free = false;
        tracker.Tick(1);
        player.SetPosition(player.Camera.Position + new System.Numerics.Vector3(3, 0, 4));
        player.Inventory.Add(session.BlockRegistry.GetBlockId("core:wood_planks"), 8);
        tracker.Tick(1);
        Assert.Empty(shown);
        free = true;
        tracker.Tick(0.1);
        Assert.Single(shown);
        tracker.Tick(0.1);
        Assert.Equal(2, shown.Count);
        Assert.Equal(1, tracker.Progress.Stats.BlocksBroken);
        Assert.Equal(5, tracker.Progress.Stats.Distance, 3);

        tracker.Save();
        var again = new ProgressTracker(player, session.BlockRegistry, _root.FullName, _ => true);
        Assert.Equal(["planks", "wood"], again.Progress.ReachedIds.Order());
    }
}
