using System.Text.Json.Nodes;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>
/// What the mods let the player choose, drawn from the description in each mod's settings.json, so a mod needs no UI of
/// its own. Mods build their content with these values, so a change counts for the next world that is opened.
/// </summary>
internal sealed class ModsTab(bool inGame, Action changed) : ISettingsTab
{
    private readonly HashSet<ModEntry> _changed = [];

    public string Title => T("settings.tab.mods");

    public void Draw(Ui ui)
    {
        var mods = ContentFolders.Mods.Mods.Where(mod => mod.Enabled && mod.Settings.All.Count > 0).ToList();
        if (mods.Count == 0)
        {
            ui.ColoredLabel(UiTheme.WeakText, T("settings.mods.none"));
            return;
        }
        if (inGame) ui.ColoredLabel(UiTheme.WeakText, T("settings.mods.later"));
        foreach (var mod in mods)
        {
            ui.Horizontal(row =>
            {
                row.Heading(mod.Manifest.Name);
                if (mod.Settings.All.Any(setting => mod.Settings.IsChosen(setting.Key)) && row.Button(T("settings.mods.defaults")).Clicked)
                    foreach (var setting in mod.Settings.All) Choose(mod, setting, null);
            });
            // A value can be the mistake, so a broken mod keeps its settings here.
            if (mod.Problem is { Kind: ModProblemKind.Broken } problem) ui.ColoredLabel(UiTheme.Bad, T("menu.mods.problem.broken", problem.Args));
            SettingRows.Show(ui, $"settings-mod-{mod.Id}", rows =>
            {
                foreach (var setting in mod.Settings.All) DrawSetting(rows, mod, setting);
            });
            ui.Separator();
        }
    }

    private void DrawSetting(SettingRows rows, ModEntry mod, ModSetting setting)
    {
        // A mod can translate them in its Text files.
        string key = $"mod.{mod.Id}.{setting.Key}", name = All.GetValueOrDefault(key, setting.Name), hint = All.GetValueOrDefault(key + ".hint", setting.Description);
        var value = mod.Settings.Get(setting.Key);
        switch (setting.Type)
        {
            case ModSettingType.Bool:
                rows.Toggle(name, value.GetValue<bool>(), on => Choose(mod, setting, JsonValue.Create(on)), hint);
                break;
            case ModSettingType.Number when setting is { Min: { } min, Max: { } max }:
                rows.Slider(name, ModSetting.NumberOf(value), min, max, setting.Step, number => Choose(mod, setting, JsonValue.Create(number)), hint);
                break;
            case ModSettingType.Number:
                rows.Custom(name, row =>
                {
                    double number = ModSetting.NumberOf(value);
                    if (row.Add(new Egui.Widgets.DragValue<double>(ref number)).Changed) Choose(mod, setting, JsonValue.Create(number));
                }, hint);
                break;
            case ModSettingType.Choice:
                rows.Choice(name, setting.Choices.Select(choice => (choice, All.GetValueOrDefault($"{key}.{choice}", choice))), value.GetValue<string>(), choice => Choose(mod, setting, JsonValue.Create(choice)), hint);
                break;
            default:
                rows.Custom(name, row =>
                {
                    string text = value.GetValue<string>();
                    if (row.TextEditSingleline(ref text).Changed) Choose(mod, setting, JsonValue.Create(text));
                }, hint);
                break;
        }
    }

    private void Choose(ModEntry mod, ModSetting setting, JsonValue? value)
    {
        if (mod.Settings.Set(setting.Key, value)) _changed.Add(mod);
    }

    public void Closed()
    {
        if (_changed.Count == 0) return;
        foreach (var mod in _changed) ContentFolders.Mods.TrySaveSettings(mod);
        _changed.Clear();
        changed();
    }
}
