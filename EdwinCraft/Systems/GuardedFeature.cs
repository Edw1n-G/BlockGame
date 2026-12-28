using EdwinCraft.Core.Content;
using EdwinCraft.Core.Content.Mods;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Graphics.UI.Pages;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Egui;

namespace EdwinCraft.Systems;

/// <summary>
/// A feature of a mod. When something goes wrong in it, it is switched off for this world and the player is told; the
/// game goes on. Only what the game calls through this class (the hooks, keys, pages, parts of the display) is covered:
/// not events the feature subscribed to itself and no threads it started.
/// </summary>
internal sealed class GuardedFeature : IGameSystem
{
    private readonly string _name;
    private readonly ModEntry _mod;
    private readonly GameWorld _game;
    private IGameSystem? _inner;

    private GuardedFeature(string name, ModEntry mod, GameWorld game) => (_name, _mod, _game) = (name, mod, game);

    /// <summary>The feature itself; null once it is switched off.</summary>
    public IGameSystem? Inner => Failed ? null : _inner;
    public bool Failed { get; private set; }

    /// <summary>Creates a mod's feature; null when it has nothing to do in this world or failed at once.</summary>
    public static GuardedFeature? Create(GameFeature feature, ModEntry mod, GameWorld game)
    {
        var guard = new GuardedFeature(feature.Name, mod, game);
        guard.Run(() => guard._inner = feature.Create(game));
        return guard.Inner == null ? null : guard;
    }

    /// <summary>Runs something the feature handed over, as part of it.</summary>
    public void Run(Action action)
    {
        if (Failed) return;
        var outer = _game.Running;
        _game.Running = this;
        try { action(); }
        catch (Exception e) { Fail(e); }
        finally { _game.Running = outer; }
    }

    /// <summary>Draws a page of the feature.</summary>
    public void Draw(IUiPage page, Ui ui, Action close)
    {
        if (Failed) return;
        var outer = _game.Running;
        _game.Running = this;
        try { page.Draw(ui, close); }
        catch (Exception e) { Fail(e); }
        finally { _game.Running = outer; }
    }

    // Without a closure, because the hooks run every frame.
    private void Call<T>(Action<IGameSystem, T> hook, T value)
    {
        if (Failed || _inner is not { } inner) return;
        var outer = _game.Running;
        _game.Running = this;
        try { hook(inner, value); }
        catch (Exception e) { Fail(e); }
        finally { _game.Running = outer; }
    }

    private void Fail(Exception e)
    {
        if (Failed) return;
        Failed = true;
        Console.Error.WriteLine($"[Mods] {_name} is switched off, because it failed: {e}");
        _mod.Warn($"{_name}: {e.Message}");
        _game.Host.ShowNotice(UiText.T("hud.mod_failed", _mod.Manifest.Name, _name));
        // Whatever it holds should still be released.
        try { _inner?.Exit(); }
        catch (Exception again) { Console.Error.WriteLine($"[Mods] {_name} could not end either: {again.Message}"); }
    }

    public void Update(float seconds) => Call(static (system, seconds) => system.Update(seconds), seconds);
    public void Tick(double seconds) => Call(static (system, seconds) => system.Tick(seconds), seconds);
    public void BeforeRender(Camera viewer, bool paused) => Call(static (system, frame) => system.BeforeRender(frame.viewer, frame.paused), (viewer, paused));
    public void AfterFrame() => Call(static (system, _) => system.AfterFrame(), 0);
    public void WhilePaused(double seconds) => Call(static (system, seconds) => system.WhilePaused(seconds), seconds);
    public void FillHud(HudState hud) => Call(static (system, hud) => system.FillHud(hud), hud);
    public void CloseMenu() => Call(static (system, _) => system.CloseMenu(), 0);
    public void Save() => Call(static (system, _) => system.Save(), 0);
    public void Exit() => Call(static (system, _) => system.Exit(), 0);

    public bool HasMenu
    {
        get
        {
            bool open = false;
            Run(() => open = _inner?.HasMenu == true);
            return open;
        }
    }
}

/// <summary>A part of the display that belongs to a mod's feature.</summary>
internal sealed class GuardedElement(IUiElement inner, GuardedFeature guard) : IUiElement
{
    public void Draw(Context ctx) => guard.Run(() => inner.Draw(ctx));
}

/// <summary>A page a feature opened over the running game. It closes when the feature fails.</summary>
/// <param name="guard">Null for a feature of the game itself.</param>
/// <param name="closed">Called once the page is closed.</param>
internal sealed class FeaturePage(IUiPage inner, GuardedFeature? guard, Action closed) : IUiPage
{
    public void Draw(Ui ui, Action close)
    {
        if (guard == null) inner.Draw(ui, close);
        else
        {
            // Ui lives on the stack and cannot be captured.
            guard.Draw(inner, ui, close);
            if (guard.Failed) close();
        }
    }

    public void Pressed(InputButton button) => Run(() => inner.Pressed(button));

    public bool Back()
    {
        bool used = false;
        Run(() => used = inner.Back());
        return used;
    }

    public void Closed()
    {
        Run(inner.Closed);
        closed();
    }

    private void Run(Action action)
    {
        if (guard == null) action();
        else guard.Run(action);
    }
}
