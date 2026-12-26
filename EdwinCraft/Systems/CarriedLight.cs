using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Glowing blocks (lanterns) in the hands of the player and of other players on a server light the surroundings (see
/// carried_light.glsl). For the others' lanterns it works out where walls stop the light (<see cref="LightWays"/>).
/// </summary>
/// <param name="others">Feet and held blocks of the other players, by id.</param>
public sealed class CarriedLight(PlayerCharacter player, World world, BlockRegistry blocks, Renderer renderer,
    Func<IEnumerable<(int Id, Vector3 Feet, ushort Held)>> others) : IGameFeature
{
    public static int Order => 160;

    public static IGameSystem? Create(GameWorld game) => new CarriedLight(game.Player, game.World, game.Registry, game.Renderer, () => game.Characters.RemoteHands);

    /// <summary>Highest <c>lightEmission</c> of a block.</summary>
    private const float MaxEmission = 15;
    /// <summary>How fast the light comes and goes, in full brightness per second: a change of block takes a moment.</summary>
    private const float FadeSpeed = 4;
    /// <summary>Beyond this distance another player's light is only a few pixels.</summary>
    private const float MaxDistance = 96;
    /// <summary>A light that stays in its cell looks for changed blocks this often, in seconds.</summary>
    private const float RefreshSeconds = 0.5f;
    // Hands are below the eyes, and above the feet.
    private static readonly Vector3 FromEyes = new(0, -0.4f, 0), FromFeet = new(0, 1.1f, 0);

    private sealed class Other
    {
        public Vector3 Place;
        public float Strength;
        /// <summary>Its cube in the texture, or -1, and what that holds.</summary>
        public int Cube = -1;
        public (int X, int Y, int Z) Origin;
        public float Age;
    }

    private float _strength;
    private readonly Dictionary<int, Other> _others = [];
    private readonly LightWays[] _ways = [.. Enumerable.Range(0, LightWaysTexture.Cubes).Select(_ => new LightWays())];
    private Vector3 _eye = player.Camera.Position;

    public void Update(float seconds)
    {
        _strength = Fade(_strength, Emission(player.SelectedBlockId), seconds);
        var gone = _others.Keys.ToHashSet();
        foreach (var (id, feet, held) in others())
        {
            float target = Emission(held);
            if (!_others.TryGetValue(id, out var other))
            {
                if (target == 0) continue;
                _others[id] = other = new Other();
            }
            other.Place = WorldWrap.NearestImage(feet, _eye) + FromFeet;
            other.Strength = Fade(other.Strength, Vector3.Distance(other.Place, _eye) < MaxDistance ? target : 0, seconds);
            other.Age += seconds;
            gone.Remove(id);
        }
        foreach (int id in gone) _others.Remove(id);
    }

    public void BeforeRender(Camera viewer, bool paused)
    {
        // With the debug camera the lights stay as the player sees them.
        _eye = player.Camera.Position;
        var shown = Nearest(_others.Values, o => new Vector4(o.Place, o.Strength), _eye);
        foreach (var other in _others.Values)
            if (!shown.Contains(other)) other.Cube = -1;
        var lights = renderer.CarriedLights;
        Array.Clear(lights);
        int n = 0;
        float atEyes = _strength;
        if (_strength > 0) lights[n++] = new Vector4(_eye + FromEyes, _strength);
        foreach (var other in shown)
        {
            var origin = LightWays.OriginOf(other.Place);
            if (other.Cube < 0 || origin != other.Origin || other.Age > RefreshSeconds)
            {
                if (other.Cube < 0) other.Cube = Enumerable.Range(0, LightWaysTexture.Cubes).First(c => shown.All(o => o.Cube != c));
                FindChunks(origin);
                _ways[other.Cube].Compute(other.Place, IsOpen);
                renderer.LightWays.Upload(other.Cube, _ways[other.Cube]);
                other.Origin = origin;
                other.Age = 0;
            }
            lights[CarriedLights.Max + n] = new Vector4(origin.X, origin.Y, origin.Z, other.Cube + 1);
            var light = lights[n++] = new Vector4(other.Place, other.Strength);
            atEyes = MathF.Max(atEyes, CarriedLights.LevelAt(light, _eye) * _ways[other.Cube].At(_eye));
        }
        renderer.CarriedLightAtEyes = atEyes;
    }

    // The chunks a cube lies in, looked up once: it has over ten thousand cells.
    private readonly ChunkData?[] _chunks = new ChunkData?[27];
    private (int X, int Y, int Z) _corner;

    private void FindChunks((int X, int Y, int Z) origin)
    {
        const int size = ChunkData.ChunkSize;
        _corner = (origin.X & -size, origin.Y & -size, origin.Z & -size);
        for (int i = 0; i < _chunks.Length; i++)
            _chunks[i] = world.Provider.GetChunkData(ChunkData.WorldToChunkCoord(
                _corner.X + i / 9 * size, _corner.Y + i / 3 % 3 * size, _corner.Z + i % 3 * size));
    }

    // As for the light of placed lanterns (Lod0Mesher).
    private bool IsOpen(int x, int y, int z)
    {
        const int last = ChunkData.ChunkSize - 1;
        (x, y, z) = (x - _corner.X, y - _corner.Y, z - _corner.Z);
        ushort block = _chunks[(x >> 4) * 9 + (y >> 4) * 3 + (z >> 4)]?.GetBlock(x & last, y & last, z & last) ?? 0;
        return block == 0 || blocks.IsSeeThrough(block);
    }

    private float Emission(ushort block) => block < blocks.BlockCount ? blocks.GetLightEmission(block) / MaxEmission : 0;

    /// <summary>The burning lights nearest to <paramref name="eye"/>, as many as there are cubes for.</summary>
    internal static List<T> Nearest<T>(IEnumerable<T> lights, Func<T, Vector4> place, Vector3 eye) =>
        lights.Where(l => place(l).W > 0).OrderBy(l => Vector3.DistanceSquared(place(l).AsVector3(), eye)).Take(LightWaysTexture.Cubes).ToList();

    internal static float Fade(float strength, float target, float seconds)
    {
        float step = FadeSpeed * seconds;
        return Math.Clamp(target, strength - step, strength + step);
    }
}
