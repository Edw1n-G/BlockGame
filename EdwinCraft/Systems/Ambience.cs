using System.Numerics;
using EdwinCraft.Audio;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Common;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Settings;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Core.Terrain.Generation;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// Everything the player hears: block break and place sounds, footsteps and splashes, NPC voices, the rain, cricket
/// and bird loops, and the music. Created only when an audio device exists (<see cref="SoundPlayer.TryCreate"/>).
/// </summary>
public sealed class Ambience : IGameFeature
{
    public static int Order => 240;

    public static IGameSystem? Create(GameWorld game) => SoundPlayer.TryCreate() is { } sound
        ? new Ambience(sound, game.Settings, game.World, game.Registry, game.Player, game.Clock, game.Weather, game.Biomes) : null;

    private readonly SoundPlayer _sound;
    private readonly GameSettings _settings;
    private readonly World _world;
    private readonly BlockRegistry _registry;
    private readonly PlayerCharacter _player;
    private readonly WorldClock _clock;
    private readonly LocalWeather _weather;
    private readonly BiomeMap _biomes;
    private readonly Footsteps _footsteps = new();
    private readonly JumpSounds _jumps = new();
    private readonly Surroundings _surroundings = new();
    private readonly NearbyHums _hums = new();
    private long _lastInWater = System.Diagnostics.Stopwatch.GetTimestamp(); // no splash when a world starts in the water
    private bool _paused;
    private float _seconds;

    /// <param name="biomes">Decides whether a shower is rain, snow or neither.</param>
    public Ambience(SoundPlayer sound, GameSettings settings, World world, BlockRegistry registry, PlayerCharacter player, WorldClock clock, LocalWeather weather,
        BiomeMap biomes)
    {
        _biomes = biomes;
        _sound = sound;
        _settings = settings;
        _world = world;
        _registry = registry;
        _player = player;
        _clock = clock;
        _weather = weather;
        player.BlockBroken += (position, id) => { if (settings.Sound) sound.PlayBreak(position, registry.GetSoundMaterial(id)); };
        player.BlockPlaced += (position, _) => { if (settings.Sound) sound.PlayPlace(position); };
        player.BucketUsed += position => PlayEffect(position + new Vector3(0.5f), SoundLibrary.Bucket);
        player.Ate += _ => { if (settings.Sound) sound.PlayEating(player.Camera.Position); };
    }

    /// <summary>An NPC calls out (see <see cref="Npc.TakeVoiceCue"/>).</summary>
    public void PlayVoice(Entity npc)
    {
        if (_settings.Sound) _sound.PlayVoice(npc.Body.Position + new Vector3(0, 1.5f, 0),
            npc.Animator.Model.Npc.Voice ?? SoundLibrary.Voice(npc.Animator.Model.Name));
    }

    /// <summary>Plays a one-off effect from Content/*/Sounds (<paramref name="sound"/>.wav or its _0, _1 variants) at a position; silent when the file is missing.</summary>
    public void PlayEffect(Vector3 position, string sound)
    {
        if (_settings.Sound) _sound.PlayVoice(position, sound);
    }

    /// <summary>Plays a noise out of the dark of a cave (<see cref="Core.Common.CaveScares"/>), which carries farther than other effects.</summary>
    public void PlayInTheDark(Vector3 position, string sound, bool behindWall)
    {
        if (_settings.Sound) _sound.PlayFar(position, sound, behindWall);
    }

    public void Update(float seconds)
    {
        _seconds = seconds;
        _sound.UpdateMusic(seconds, _settings.Music && _settings.Sound);
    }

    public void BeforeRender(Camera viewer, bool paused)
    {
        _paused = paused;
        _sound.SetListener(viewer.Position, viewer.Front, viewer.GlobalUp);
        _sound.SetVolume(_settings.SoundVolume);
        bool on = _settings.Sound && !paused;
        float daylight = _clock.Daylight;
        var eye = viewer.Position;
        float rain = _weather.RainAt(eye);
        _sound.SetCrickets(CricketLoudness(daylight, rain, on, eye.Y < TerrainGenerator.SeaLevel));
        _sound.SetWind(WindLoudness(rain, on, eye.Y < TerrainGenerator.SeaLevel));
        _sound.SetBirds(BirdLoudness(daylight, rain, on, eye.Y < TerrainGenerator.SeaLevel || eye.Y > _biomes.SnowLineAt((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Z))));
        _sound.SetRain(RainLoudness(rain, _biomes.PrecipitationAt(eye), on,
            _world.IsFluid((int)MathF.Floor(eye.X), (int)MathF.Floor(eye.Y), (int)MathF.Floor(eye.Z))));
        HearRoom(eye);
        if (!paused) _hums.Update(eye, _seconds, HumAt);
        _sound.SetHums(on ? _hums.Heard : []);
        PlayFootsteps();
        PlayJumps();
    }

    private void HearRoom(Vector3 ear)
    {
        _surroundings.Update(ear, IsWall);
        bool underWater = _world.IsFluid((int)MathF.Floor(ear.X), (int)MathF.Floor(ear.Y), (int)MathF.Floor(ear.Z));
        _sound.SetRoom(RoomEffect.Room.For(_surroundings.Enclosure, _surroundings.Size, underWater));
    }

    // Not World.IsSolidForMovement: that takes chunks that are not loaded for solid, and the open sky would echo.
    private bool IsWall(int x, int y, int z) => _world.GetBlockAt(x, y, z) is var block && block != 0 && _registry.IsSolid(block);

    private string? HumAt(int x, int y, int z) => _world.GetBlockAt(x, y, z) is var block && block != 0 ? _registry.GetHum(block) : null;

    /// <summary>
    /// How loud the rain loop plays: the rain intensity, much quieter for snow, and
    /// silent where nothing falls, under water, while paused or with sounds off.
    /// </summary>
    internal static float RainLoudness(float intensity, PrecipitationKind kind, bool soundOn, bool underWater) =>
        !soundOn || underWater || kind == PrecipitationKind.None ? 0 : kind == PrecipitationKind.Snow ? intensity * 0.25f : intensity;

    /// <summary>
    /// How loud the night crickets play: rising as the light fades below about half daylight, hushed by
    /// rain, and silent below sea level (underground or under water), while paused or with sounds off.
    /// </summary>
    internal static float CricketLoudness(float daylight, float rainIntensity, bool soundOn, bool belowSeaLevel) =>
        !soundOn || belowSeaLevel ? 0 : DayCycle.Nightness(daylight) * (1 - rainIntensity);

    /// <summary>
    /// How loud the outdoor wind plays: a light breeze in clear weather, louder in rain, and silent underground or
    /// under water, while paused or with sounds off.
    /// </summary>
    internal static float WindLoudness(float rainIntensity, bool soundOn, bool underground) =>
        !soundOn || underground ? 0 : 0.25f + 0.35f * Math.Clamp(rainIntensity, 0f, 1f);

    /// <summary>
    /// How loud the daytime birds sing: the mirror of the crickets, full in daylight and fading out below about
    /// three quarters of it, hushed by rain, silent below sea level and up in the snow.
    /// </summary>
    internal static float BirdLoudness(float daylight, float rainIntensity, bool soundOn, bool outOfReach)
    {
        if (!soundOn || outOfReach) return 0;
        float day = Math.Clamp((daylight - 0.6f) / (0.9f - 0.6f), 0f, 1f);
        return day * (1 - Math.Clamp(rainIntensity, 0f, 1f));
    }

    /// <summary>Plays a step sound for the block under a walking player's feet every stride, and a splash on entering water.</summary>
    private void PlayFootsteps()
    {
        var body = _player.Body;
        bool inWater = body?.InFluid == true;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        // Entering the water splashes once. Bobbing at the surface while swimming leaves the water for a moment,
        // so only a dip after at least half a second out of the water counts.
        if (inWater && System.Diagnostics.Stopwatch.GetElapsedTime(_lastInWater, now).TotalSeconds > 0.5 && _settings.Sound)
            _sound.PlaySplash(body!.Position);
        if (inWater || body == null) _lastInWater = now;
        bool walking = body is { OnGround: true, InFluid: false } && !_paused;
        if (!_footsteps.Advance(body?.Position ?? default, walking) || !_settings.Sound) return;
        _sound.PlayStep(body!.Position, _registry.GetSoundMaterial(GroundUnder(body.Position)));
    }

    /// <summary>Jumping off and landing sound like the ground, and a deep fall ends with a thud.</summary>
    private void PlayJumps()
    {
        if (_jumps.Update(_player.Body) is not { } heard || !_settings.Sound || _paused) return;
        var feet = _player.Body!.Position;
        _sound.PlayStep(feet, _registry.GetSoundMaterial(GroundUnder(feet)), heard.Feet);
        if (heard.Thud > 0) _sound.PlayLanding(feet, heard.Thud);
    }

    /// <summary>
    /// The block a player stands on, or just jumped off. At the edge of a block the cell below the middle of the feet is
    /// air, so the corners count too.
    /// </summary>
    private ushort GroundUnder(Vector3 feet)
    {
        // A look after a jump comes when the feet are already up to a tick or two above the ground.
        foreach (float depth in (ReadOnlySpan<float>)[0.05f, 0.6f])
        foreach (var (x, z) in (ReadOnlySpan<(int, int)>)[(0, 0), (-1, -1), (-1, 1), (1, -1), (1, 1)])
        {
            ushort block = _world.GetBlockAt((int)MathF.Floor(feet.X + x * PlayerBody.HalfWidth), (int)MathF.Floor(feet.Y - depth),
                (int)MathF.Floor(feet.Z + z * PlayerBody.HalfWidth));
            if (block != 0 && _registry.IsSolid(block)) return block;
        }
        return 0;
    }

    public void Exit() => _sound.Dispose();
}
