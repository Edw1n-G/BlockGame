using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Glowing blocks (lanterns) in the hands of the player and of other players on a server light the surroundings (see
/// carried_light.glsl). Another player's light goes out while terrain hides them, or it would shine through walls.
/// </summary>
/// <param name="others">Feet and held blocks of the other players, by id.</param>
public sealed class CarriedLight(PlayerCharacter player, World world, BlockRegistry blocks, Renderer renderer,
    Func<IEnumerable<(int Id, Vector3 Feet, ushort Held)>> others) : IGameSystem
{
    /// <summary>Highest <c>lightEmission</c> of a block.</summary>
    private const float MaxEmission = 15;
    /// <summary>How fast the light comes and goes, in full brightness per second: a change of block takes a moment.</summary>
    private const float FadeSpeed = 4;
    /// <summary>Beyond this distance another player's light is only a few pixels.</summary>
    private const float MaxDistance = 96;
    /// <summary>Seconds between two looks for walls in between.</summary>
    private const float SightSeconds = 0.15f;
    // Hands are below the eyes, and above the feet.
    private static readonly Vector3 FromEyes = new(0, -0.4f, 0), FromFeet = new(0, 1.1f, 0), AboveHead = new(0, 2.2f, 0);

    private sealed class Other
    {
        public Vector3 Place;
        public float Strength;
        public bool Seen;
    }

    private float _strength, _sinceSight = SightSeconds;
    private readonly Dictionary<int, Other> _others = [];
    private Vector3 _eye = player.Camera.Position;

    public void Update(float seconds)
    {
        _strength = Fade(_strength, Emission(player.HeldBlockId), seconds);
        bool look = (_sinceSight += seconds) >= SightSeconds;
        if (look) _sinceSight = 0;
        var gone = _others.Keys.ToHashSet();
        foreach (var (id, feet, held) in others())
        {
            float target = Emission(held);
            if (!_others.TryGetValue(id, out var other))
            {
                if (target == 0) continue;
                _others[id] = other = new Other();
            }
            var near = WorldWrap.NearestImage(feet, _eye);
            // A new light is looked at at once.
            if (look || other.Strength == 0)
                other.Seen = Vector3.Distance(near, _eye) < MaxDistance && (Sees(_eye, near + FromFeet) || Sees(_eye, near + AboveHead));
            other.Place = near + FromFeet;
            other.Strength = Fade(other.Strength, other.Seen ? target : 0, seconds);
            gone.Remove(id);
        }
        foreach (int id in gone) _others.Remove(id);
    }

    public void BeforeRender(Camera viewer, bool paused)
    {
        // With the debug camera the lights stay as the player sees them.
        _eye = player.Camera.Position;
        Choose(renderer.CarriedLights, new Vector4(player.Camera.Position + FromEyes, _strength),
            _others.Values.Select(o => new Vector4(o.Place, o.Strength)), _eye);
    }

    private float Emission(ushort block) => block < blocks.BlockCount ? blocks.GetLightEmission(block) / MaxEmission : 0;

    /// <summary>Fills <paramref name="lights"/> with the burning lights, the own one first and then the nearest others.</summary>
    internal static void Choose(Vector4[] lights, Vector4 own, IEnumerable<Vector4> others, Vector3 eye)
    {
        Array.Clear(lights);
        int n = 0;
        if (own.W > 0) lights[n++] = own;
        foreach (var light in others.Where(o => o.W > 0).OrderBy(o => Vector3.DistanceSquared(o.AsVector3(), eye)))
        {
            if (n == lights.Length) break;
            lights[n++] = light;
        }
    }

    /// <summary>Whether no opaque block lies between two places.</summary>
    private bool Sees(Vector3 from, Vector3 to)
    {
        const float step = 0.4f;
        int steps = (int)(Vector3.Distance(from, to) / step);
        for (int i = 1; i <= steps; i++)
        {
            var p = Vector3.Lerp(from, to, (float)i / (steps + 1));
            ushort block = world.GetBlockAt((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z));
            if (block != 0 && !blocks.IsTransparent(block)) return false;
        }
        return true;
    }

    internal static float Fade(float strength, float target, float seconds)
    {
        float step = FadeSpeed * seconds;
        return Math.Clamp(target, strength - step, strength + step);
    }
}
