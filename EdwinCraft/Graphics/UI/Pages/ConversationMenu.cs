using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Input;
using Egui;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Graphics.UI.Pages;

/// <summary>Someone the player talks to, as the menu shows it.</summary>
/// <param name="Trades">What they give (output) and want for it (inputs).</param>
/// <param name="GoOn">Makes them say something else.</param>
/// <param name="Errand">What they ask for today; null for nothing.</param>
public sealed record ConversationView(string Name, string Line, IReadOnlyList<Recipe> Trades, Action GoOn, ErrandView? Errand = null);

/// <summary>A favour someone asks for.</summary>
/// <param name="Deal">What they want (inputs) and give (output).</param>
/// <param name="Done">Tells them that they got it.</param>
public sealed record ErrandView(string Line, Recipe Deal, Action Done);

/// <summary>What someone says and trades.</summary>
internal sealed class ConversationMenu(HudState hud, BlockRegistry registry, HotbarIcons icons, KeyBindings bindings) : IUiElement
{
    private const float Width = 460;
    private readonly RecipeRow _row = new(registry, icons);

    public void Draw(Context ctx)
    {
        if (hud.Conversation is not { } talk) return;
        new Egui.Containers.Area("Conversation")
            .Anchor(Align2.CenterCenter, new EVec2(0, -40))
            .Show(ctx, ui => new Egui.Containers.Frame { Fill = Color32.FromBlackAlpha(220), InnerMargin = Margin.Same(14) }
                .Show(ui, menu =>
                {
                    menu.SetWidth(Width);
                    menu.Heading(talk.Name);
                    menu.Label(talk.Line);
                    if (menu.Button(T("talk.go_on")).Clicked) talk.GoOn();
                    menu.Separator();
                    if (talk.Errand is { } errand)
                    {
                        menu.Label(T(hud.Inventory == null ? "talk.errand.flying" : "talk.errand"));
                        menu.Label(errand.Line);
                        if (_row.Draw(ctx, menu, hud.Inventory, errand.Deal, T("talk.hand_over"), "talk.wants")) errand.Done();
                        menu.Separator();
                    }
                    if (talk.Trades.Count > 0)
                    {
                        menu.Label(T(hud.Inventory == null ? "talk.trades.flying" : "talk.trades"));
                        foreach (var trade in talk.Trades) _row.Draw(ctx, menu, hud.Inventory, trade, T("talk.trade"), "talk.wants");
                        menu.Separator();
                    }
                    menu.Label(T("crafting.hint", KeyNames.List([.. bindings.For(Actions.ToggleCrafting), .. bindings.For(Actions.Close)])));
                }));
    }
}
