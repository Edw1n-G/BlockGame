using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Feeding animals: the place button gives one the food in the hand (<see cref="Npc.Feed"/>). A walking player uses up
/// one piece. One that has milk fills the jug in the hand, one with wool is shorn (<see cref="NpcProduct.Tool"/>). The animals of a server are fed by the server (<see cref="Multiplayer.SendNpcFeed"/>).
/// </summary>
public sealed class Feeding(PlayerCharacter player, BlockRegistry registry, Func<Multiplayer?> multiplayer, Action<Vector3, string> playSound)
{
    /// <summary>What the place button does with an animal; null when there is nothing to give it.</summary>
    public Action<bool>? UseOf(Entity entity)
    {
        ushort food = player.SelectedBlockId;
        if (entity.KnockedOut || !entity.Animator.Model.Npc.Animal) return null;
        if (entity.Animator.Model.Npc.Product is { Tool: { } tool } product && registry.GetBlockName(food) == tool)
            return registry.TryGetBlockId(product.Block, out ushort given) ? walking => Take(entity, product, food, given, walking) : null;
        if (!registry.IsFodder(food)) return null;
        return walking =>
        {
            if (walking && player.Inventory.Count(food) == 0 || !Feed(entity)) return;
            if (walking) player.Inventory.TryTake(food);
            var mouth = entity.Body.Position + new Vector3(0, entity.Animator.Model.Body.Height * 0.8f, 0);
            playSound(mouth, "eat");
            playSound(mouth, entity.Animator.Model.Npc.Voice ?? SoundLibrary.Voice(entity.Animator.Model.Name));
        };
    }

    private void Take(Entity animal, NpcProduct product, ushort tool, ushort given, bool walking)
    {
        if (walking && player.Inventory.Count(tool) == 0 || !TakeProduct(animal)) return;
        if (walking && (product.With != null || player.Inventory.TryTake(tool))) player.Inventory.Add(given, Random.Shared.Next(product.Count) + 1);
        playSound(animal.Body.Position + new Vector3(0, 0.4f, 0), product.With != null ? "break_leaves" : SoundLibrary.Splash);
    }

    private bool TakeProduct(Entity animal) => animal switch
    {
        Npc own => own.TakeProduct(),
        // The server says so in its next snapshot; until then a second click must not fill another jug.
        RemoteNpc { HasProduct: true } shared when multiplayer()?.SendNpcFeed(shared.ServerId) == true => shared.TakeProduct(),
        _ => false,
    };

    private bool Feed(Entity animal) => animal switch
    {
        Npc own => own.Feed(),
        // One that runs away does not eat; the server would say the same.
        RemoteNpc { IsRunning: false } shared => multiplayer()?.SendNpcFeed(shared.ServerId) == true,
        _ => false,
    };
}
