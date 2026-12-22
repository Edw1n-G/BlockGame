using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Feeding animals: the place button gives one the food in the hand (<see cref="Npc.Feed"/>). A walking player uses up
/// one piece. A server moves its animals itself and has no message for this, so there they only come for the food.
/// </summary>
public sealed class Feeding(PlayerCharacter player, BlockRegistry registry, Action<Vector3, string> playSound)
{
    /// <summary>What the place button does with an animal; null when there is nothing to give it.</summary>
    public Action<bool>? UseOf(Entity entity)
    {
        ushort food = player.HeldBlockId;
        if (entity is not Npc { KnockedOut: false } animal || !animal.Animator.Model.Npc.Animal || registry.GetFood(food) <= 0) return null;
        return walking =>
        {
            if (walking && player.Inventory.Count(food) == 0 || !animal.Feed()) return;
            if (walking) player.Inventory.TryTake(food);
            var mouth = animal.Body.Position + new Vector3(0, animal.Animator.Model.Body.Height * 0.8f, 0);
            playSound(mouth, "eat");
            playSound(mouth, animal.Animator.Model.Npc.Voice ?? SoundLibrary.Voice(animal.Animator.Model.Name));
        };
    }
}
