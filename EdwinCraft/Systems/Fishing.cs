using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// The fishing rod (<see cref="Angling"/>): a click of the place button throws the float onto water, rings show where it
/// swims, and when it goes down with a splash the next click lands the fish. Each player fishes alone, so a server needs
/// to know nothing of it.
/// </summary>
public sealed class Fishing : IGameFeature
{
    public static int Order => 200;

    public static IGameSystem? Create(GameWorld game) => new Fishing(game.Player, game.World, game.Registry, game.Particles,
        (place, distance) => game.Find<Fishes>()?.Near(place, distance) == true, game.PlaySound);

    private const float RingSeconds = 0.4f;

    private readonly PlayerCharacter _player;
    private readonly World _world;
    private readonly BlockParticles _particles;
    private readonly Action<Vector3, string> _playSound;
    private readonly Func<Vector3, float, bool> _schoolNear;
    private readonly Angling _angling = new(Random.Shared);
    private readonly ushort _rod, _fish, _water;
    private readonly float _drops, _wood;
    private float _untilRing;

    /// <param name="schoolNear">Whether fish swim within a distance of a place.</param>
    public Fishing(PlayerCharacter player, World world, BlockRegistry registry, BlockParticles particles, Func<Vector3, float, bool> schoolNear, Action<Vector3, string> playSound)
    {
        (_player, _world, _particles, _schoolNear, _playSound) = (player, world, particles, schoolNear, playSound);
        _rod = registry.GetRoleBlock(BlockRoles.FishingRod);
        _fish = registry.GetRoleBlock(BlockRoles.Fish);
        _water = registry.GetRoleBlock(BlockRoles.Water);
        if (_water != 0) _drops = registry.Get(_water, BlockRegistry.Top);
        if (_rod != 0) _wood = registry.Get(_rod, BlockDefinitionLoader.Front);
        if (_rod == 0 || _fish == 0 || _water == 0) return;
        _angling.Bitten += at => Splash(at, 16, 2.6f);
        player.UseHeld += Use;
        player.Wrapped += _ => _angling.PutAway();
    }

    private void Splash(Vector3 at, int drops, float up)
    {
        _particles.Burst(at, _drops, drops, outward: 1.2f, up, wet: true, smaller: 0.5f);
        _playSound(at, SoundLibrary.Splash);
    }

    private bool Use(ushort held, bool repeated)
    {
        if (held != _rod) return false;
        if (_angling.Float is { } at)
        {
            if (repeated) return true;
            if (_angling.PullIn() == Pull.Fish)
            {
                if (_player.IsWalking) _player.Inventory.Add(_fish);
                _playSound(_player.Camera.Position, "pickup");
            }
            Splash(at, 8, 1.6f);
            return true;
        }
        if (Angling.Aim(_player.Camera.Position, _player.Camera.Front, IsWater, _world.IsSolidForMovement) is not { } spot) return false;
        // Holding on after pulling in does not throw it out again.
        if (repeated) return true;
        _angling.Cast(spot);
        _untilRing = RingSeconds;
        Splash(spot, 8, 1.6f);
        return true;
    }

    private bool IsWater(int x, int y, int z) => _world.GetBlockAt(x, y, z) == _water;

    public void Update(float seconds)
    {
        if (_angling.Float is not { } at) return;
        if (_player.SelectedBlockId != _rod || !IsWater((int)MathF.Floor(at.X), (int)MathF.Round(at.Y) - 1, (int)MathF.Floor(at.Z)))
        {
            _angling.PutAway();
            return;
        }
        _angling.Update(seconds, _player.Camera.Position, _schoolNear(at, Angling.SchoolDistance));
        if ((_untilRing -= seconds) > 0) return;
        // The float itself: bits of wood that bob in a ring of drops, and spray while something pulls at it.
        _untilRing = _angling.Biting ? 0.15f : RingSeconds;
        _particles.Burst(at, _drops, _angling.Biting ? 8 : 4, outward: 0.5f, up: _angling.Biting ? 2.2f : 0.7f, wet: true, smaller: 0.5f);
        if (!_angling.Biting) _particles.Burst(at, _wood, 3, outward: 0.1f, up: 1.2f, wet: false);
    }
}
