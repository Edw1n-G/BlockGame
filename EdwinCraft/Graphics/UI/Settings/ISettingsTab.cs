using Egui;

namespace EdwinCraft.Graphics.UI.Settings;

/// <summary>One tab of the <see cref="SettingsPage"/>. A change counts at once, unless the tab says otherwise.</summary>
internal interface ISettingsTab
{
    string Title { get; }

    void Draw(Ui ui);

    /// <summary>The page was closed.</summary>
    void Closed() { }
}
