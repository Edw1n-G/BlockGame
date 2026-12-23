using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Feeding animals: the place button gives one the food in the hand (<see cref="Npc.Feed"/>). A walking player uses up
/// one piece. The animals of a server are fed by the server (<see cref="Multiplayer.SendNpcFeed"/>).
/// </summary>
public sealed class Feeding(PlayerCharacter player, BlockRegistry registry, Func<Multiplayer?> multiplayer, Action<Vector3, string> playSound)
{
    /// <summary>What the place button does with an animal; null when there is nothing to give it.</summary>
    public Action<bool>? UseOf(Entity entity)
    {
        ushort food = player.SelectedBlockId;
        if (entity.KnockedOut || !entity.Animator.Model.Npc.Animal || registry.GetFood(food) <= 0) return null;
        return walking =>
        {
            if (walking && player.Inventory.Count(food) == 0 || !Feed(entity)) return;
            if (walking) player.Inventory.TryTake(food);
            var mouth = entity.Body.Position + new Vector3(0, entity.Animator.Model.Body.Height * 0.8f, 0);
            playSound(mouth, "eat");
            playSound(mouth, entity.Animator.Model.Npc.Voice ?? SoundLibrary.Voice(entity.Animator.Model.Name));
        };
    }

    private bool Feed(Entity animal) => animal switch
    {
        Npc own => own.Feed(),
        // One that runs away does not eat; the server would say the same.
        RemoteNpc { IsRunning: false } shared => multiplayer()?.SendNpcFeed(shared.ServerId) == true,
        _ => false,
    };
}
