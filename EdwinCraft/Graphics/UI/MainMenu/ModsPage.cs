using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Core.Settings;
using EdwinCraft.Graphics.UI.Pages;
using Egui;
using Egui.Containers;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.MainMenu;

/// <summary>All mods in loading order: switch them on and off, move them, see what is wrong with one and where two contradict each other.</summary>
/// <param name="read">Reads the mods again.</param>
internal sealed class ModsPage(GameSettings settings, Action read) : IUiPage
{
    // Done after drawing, because it replaces the list that is being drawn.
    private Action? _change;

    public void Draw(Ui ui, Action close)
    {
        var mods = ContentFolders.Mods;
        ui.Horizontal(row =>
        {
            row.Heading(T("menu.mods.title"));
            if (row.Button(T("controls.back")).Clicked) close();
            if (row.Button(T("menu.mods.folder")).Clicked) OpenFolder();
            if (row.Button(T("menu.mods.reload")).Clicked) _change = () => { };
        });
        ui.ColoredLabel(UiTheme.WeakText, T("menu.mods.hint", ModOptions.PlayerFolder));
        ui.Separator();
        ScrollArea.Vertical.AutoShrink((false, false)).Show(ui, list =>
        {
            if (mods.Mods.Count == 0) list.Label(T("menu.mods.none"));
            if (mods.Content.Conflicts.Count > 0) DrawConflicts(list, mods);
            foreach (var mod in mods.Mods) DrawMod(list, mods, mod);
        });
        if (_change == null) return;
        _change();
        _change = null;
        read();
    }

    private void DrawMod(Ui list, ModSet mods, ModEntry mod)
    {
        UiTheme.Panel().Show(list, panel =>
        {
            panel.Horizontal(row =>
            {
                bool enabled = mod.Enabled;
                if (row.Checkbox(ref enabled, "").Changed) _change = () => Enable(mod.Id, enabled);
                row.ColoredLabel(mod.Loaded ? UiTheme.Text : UiTheme.WeakText, mod.Manifest.Name);
                row.ColoredLabel(UiTheme.WeakText, mod.Manifest.Version.Text);
                if (mod.Manifest.Authors.Count > 0) row.ColoredLabel(UiTheme.WeakText, T("menu.mods.by", string.Join(", ", mod.Manifest.Authors)));
                row.ColoredLabel(UiTheme.Info, T(SideKey(mod.Manifest.Side)));
                if ((mod.Manifest.Code ?? mod.Manifest.ServerCode) != null) row.ColoredLabel(UiTheme.Accent, T("menu.mods.code"));
                DrawMove(row, mods, mod, -1, "menu.mods.earlier");
                DrawMove(row, mods, mod, 1, "menu.mods.later");
            });
            if (mod.Manifest.Description.Length > 0) panel.Label(mod.Manifest.Description);
            if (mod.Manifest.After.Any())
                panel.ColoredLabel(UiTheme.WeakText, T("menu.mods.names", string.Join(", ", mod.Manifest.After.Select(other => $"{other.Key} {other.Value}".TrimEnd()))));
            if (mod.Problem is { } problem) panel.ColoredLabel(UiTheme.Bad, T(ProblemKey(problem.Kind), problem.Args));
            foreach (string warning in mod.Warnings) panel.ColoredLabel(UiTheme.Accent, T("menu.mods.warning", warning));
        });
        list.AddSpace(4);
    }

    // Only as far as the mods themselves allow it.
    private void DrawMove(Ui row, ModSet mods, ModEntry mod, int by, string text)
    {
        if (mods.Moved(mod.Id, by) is { } order && row.Button(T(text)).Clicked) _change = () => settings.ModOrder = order;
    }

    private static void DrawConflicts(Ui list, ModSet mods)
    {
        list.ColoredLabel(UiTheme.Accent, T("menu.mods.conflicts"));
        foreach (var conflict in mods.Content.Conflicts) list.Label(T("menu.mods.conflict", conflict.What, conflict.Winner, conflict.Loser));
        list.Separator();
    }

    private void Enable(string id, bool on) => settings.DisabledMods = on ? [.. settings.DisabledMods.Where(other => other != id)] : [.. settings.DisabledMods.Append(id).Distinct()];

    private static string SideKey(ModSide side) => side switch
    {
        ModSide.Client => "menu.mods.side.client",
        ModSide.Server => "menu.mods.side.server",
        _ => "menu.mods.side.both"
    };

    private static string ProblemKey(ModProblemKind kind) => kind switch
    {
        ModProblemKind.Duplicate => "menu.mods.problem.duplicate",
        ModProblemKind.Missing => "menu.mods.problem.missing",
        ModProblemKind.NotLoaded => "menu.mods.problem.notloaded",
        ModProblemKind.WrongVersion => "menu.mods.problem.wrongversion",
        ModProblemKind.Circle => "menu.mods.problem.circle",
        _ => "menu.mods.problem.broken"
    };

    private static void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(ModOptions.PlayerFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ModOptions.PlayerFolder) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Console.Error.WriteLine($"[Mods] Could not open {ModOptions.PlayerFolder}: {e.Message}");
        }
    }
}
