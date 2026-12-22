using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Content;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.Player;
using EdwinCraft.Graphics.UI.Pages;

namespace EdwinCraft.Systems;

/// <summary>
/// Talking to people: the place button on one opens what they say and what they trade (<see cref="NpcTraits.Trades"/>).
/// Someone who was hit does not trade until they have recovered. Inventories belong to each player's own game, so this
/// is the same on a server.
/// </summary>
public sealed class Conversations(BlockRegistry registry, Func<bool> isNight, Func<bool> isRaining) : IGameSystem
{
    private readonly Random _random = new();
    private string? _last;

    /// <summary>The conversation on the screen; null while there is none.</summary>
    public ConversationView? Open { get; private set; }

    /// <summary>Raised when someone has answered.</summary>
    public event Action? Opened;

    /// <summary>What the place button does with a character; null when it is not someone to talk to.</summary>
    public Action<bool>? UseOf(Entity entity)
    {
        // Asked every frame while one is under the crosshair.
        var model = entity.Animator.Model;
        if (model.Npc.Animal || entity.KnockedOut || !UiText.All.ContainsKey(SmallTalk.NameKey(model.Name))) return null;
        return _ => Start(entity);
    }

    private string? Say(Entity entity) => SmallTalk.Pick(entity.Animator.Model, entity.Health < Npc.MaxHealth, isNight(), isRaining(),
        UiText.All.ContainsKey, _random, _last);

    private void Start(Entity entity)
    {
        var model = entity.Animator.Model;
        var trades = entity.Health < Npc.MaxHealth ? []
            : Crafting.Resolve(model.Npc.Trades, block => registry.TryGetBlockId(block, out ushort id) ? id : null);
        Open = new ConversationView(UiText.T(SmallTalk.NameKey(model.Name)), Next(), trades, () => Open = Open! with { Line = Next() });
        Opened?.Invoke();

        string Next()
        {
            _last = Say(entity) ?? _last;
            return _last is { } line ? UiText.T(line) : "";
        }
    }

    public void Close() => Open = null;

    public void Exit() => Open = null;
}
