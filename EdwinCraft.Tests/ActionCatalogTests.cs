using EdwinCraft.Core.Settings;
using EdwinCraft.Input;
using Silk.NET.Input;

namespace EdwinCraft.Tests;

public class ActionCatalogTests
{
    [Fact]
    public void EveryActionHasExactlyOneEntryWithAnInput()
    {
        foreach (var action in Enum.GetValues<Actions>())
        {
            var entries = ActionCatalog.All.Where(a => a.Action == action).ToList();
            Assert.True(entries.Count == 1, $"{action} has {entries.Count} catalog entries");
            Assert.True(entries[0].Key != null || entries[0].Mouse != null, $"{action} has no default input");
        }
    }

    [Fact]
    public void NoTwoActionsShareADefaultKey()
    {
        var keys = ActionCatalog.All.Where(a => a.Key != null).GroupBy(a => a.Key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(keys);
    }

    [Fact]
    public void RowsGroupActionsWithTheSameLabel()
    {
        var input = new InputManager();
        input.InitializeDevices(new FakeKeyboard(), new FakeMouse());
        var rows = input.ControlRows();
        Assert.Contains(("W A S D", "Bewegen"), rows);
        Assert.Contains(("1–9, Mausrad", "Block wählen"), rows);
        Assert.Contains(("C (halten)", "Zoom"), rows);
        Assert.Contains(("Linke Maustaste", "Block abbauen"), rows);
        Assert.Contains(("Leertaste", EdwinCraft.Core.Content.UiText.T(ActionCatalog.For(Actions.Up).Label)), rows);
    }

    [Fact]
    public void EveryActionHasItsOwnNameForTheControlsPage()
    {
        var names = ActionCatalog.All.Select(ActionCatalog.NameOf).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Contains("Vorwärts", names);
        Assert.Contains("Block wählen 3", names);
        Assert.DoesNotContain(names, name => name.StartsWith("action."));
    }

    [Fact]
    public void SavedBindingsReplaceDefaultsAndShowInTheList()
    {
        var input = new InputManager();
        input.InitializeDevices(new FakeKeyboard(), new FakeMouse());
        int applied = input.Bindings.Apply(new Dictionary<string, string>
        {
            ["ToggleWalkMode"] = "H", ["PickBlock"] = "Q", ["NoSuchAction"] = "X", ["Zoom"] = "NoSuchKey",
        });
        Assert.Equal(2, applied);
        Assert.Equal([Key.H], input.Bindings.For(Actions.ToggleWalkMode));
        Assert.Equal([Key.Q], input.Bindings.For(Actions.PickBlock));
        Assert.Equal([Key.C], input.Bindings.For(Actions.Zoom));
        Assert.Contains(("H", "Laufen oder Fliegen"), input.ControlRows());
    }

    [Fact]
    public void KeyBindingsAreSavedInSettingsJsonOnlyWhenChanged()
    {
        Assert.Null(UserSettings.From(new GameSettings()).KeyBindings);
        var settings = new GameSettings { KeyBindings = new Dictionary<string, string> { ["Sprint"] = "R" } };
        string path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            Assert.True(UserSettings.From(settings).TrySave(path));
            var loaded = new GameSettings();
            UserSettings.TryLoad(path)!.ApplyTo(loaded);
            Assert.Equal("R", loaded.KeyBindings["Sprint"]);
            Assert.Equal("R", loaded.Clone().KeyBindings["Sprint"]);
        }
        finally { File.Delete(path); }
    }
}
