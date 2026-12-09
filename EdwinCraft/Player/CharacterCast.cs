using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Entities;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;

namespace EdwinCraft.Player;

/// <summary>
/// The characters in a running world: the player's figure (seen in third person and from the debug camera) and
/// the wandering NPCs. Loads every model in Content/Core/Characters; "player.json" is the player, the rest are NPC kinds.
/// </summary>
public sealed class CharacterCast
{
    public const string Folder = "Characters";
    public const string PlayerModelName = "player";
    /// <summary>Horizontal speed (blocks/s) above which the player figure runs instead of walking.</summary>
    public const float RunSpeed = 6.5f;
    /// <summary>Most the head follows the look pitch, in radians.</summary>
    public const float MaxLookPitch = 0.7f;

    private readonly CharacterAnimator? _player;
    private Vector3? _lastPlayerFeet;
    private float _airSeconds;

    public NpcPopulation? Npcs { get; }
    /// <summary>Every moving character but the local player (NPCs now, remote players later).</summary>
    public EntityWorld Entities { get; } = new();
    private readonly List<EntitySnapshot> _snapshots = [];
    public IReadOnlyDictionary<string, CharacterModel> Models { get; }

    /// <param name="biomeAt">Biome of a column, for each kind's spawn biomes; null spawns every kind everywhere.</param>
    /// <param name="isNight">Whether it is night now, for day and night kinds; null counts as day.</param>
    public CharacterCast(IReadOnlyDictionary<string, CharacterModel> models, World world, BlockRegistry registry,
        Func<int, int, EdwinCraft.Core.Terrain.Generation.Biome>? biomeAt = null, Func<bool>? isNight = null)
    {
        Models = models;
        if (models.TryGetValue(PlayerModelName, out var playerModel)) _player = new CharacterAnimator(playerModel);
        var kinds = models.Where(m => m.Key != PlayerModelName).OrderBy(m => m.Key, StringComparer.Ordinal).Select(m => m.Value).ToList();
        if (kinds.Count == 0) return;
        // NPCs do not spawn on tree crowns.
        ushort leaves = registry.GetRoleBlock(BlockRoles.Leaves);
        Npcs = new NpcPopulation(kinds, world.IsSolidForMovement, world.IsFluid,
            (x, y, z) => world.Provider.GetChunkData(EdwinCraft.Core.Terrain.ChunkData.WorldToChunkCoord(x, y, z)) != null
                && world.IsSolidForMovement(x, y, z) && (leaves == 0 || world.GetBlockAt(x, y, z) != leaves),
            entities: Entities, biomeAt: biomeAt, isNight: isNight);
    }

    /// <summary>
    /// Loads every character from the Characters folders of all content namespaces (a later namespace's file replaces
    /// one with the same name); logs and skips a namespace whose files are broken.
    /// </summary>
    public static IReadOnlyDictionary<string, CharacterModel> LoadModels()
    {
        var models = new Dictionary<string, CharacterModel>();
        foreach (string directory in EdwinCraft.Core.Content.ContentFolders.Folders(Folder))
        {
            try
            {
                foreach (var (name, model) in CharacterModel.LoadDirectory(directory)) models[name] = model;
            }
            catch (Exception e) when (e is FormatException or IOException)
            {
                Console.Error.WriteLine($"[Characters] {e.Message}");
            }
        }
        return models;
    }

    /// <summary>
    /// Advances the NPCs (movement, animation, spawning) on the simulation tick; <paramref name="onVoice"/> gets NPCs
    /// that call out. Drawing interpolates between ticks (<see cref="FillDraws"/>).
    /// </summary>
    public void Tick(float seconds, Vector3 playerFeet, bool npcsEnabled, Action<Npc>? onVoice = null)
    {
        if (Npcs != null)
        {
            if (npcsEnabled) Npcs.Update(seconds, playerFeet);
            else Npcs.Clear();
        }
        Entities.Tick(seconds);
        if (Npcs == null || !npcsEnabled) return;
        foreach (var npc in Npcs.Npcs)
            if (npc.TakeVoiceCue(seconds, playerFeet)) onVoice?.Invoke(npc);
    }

    /// <summary>Advances the player figure's animation every frame, from how the player moved.</summary>
    public void Update(float seconds, Vector3 playerFeet, Vector3 look, PlayerBody? body)
    {
        if (_player == null) return;
        float speed = 0;
        if (_lastPlayerFeet is { } last && seconds > 0)
        {
            var moved = playerFeet - last;
            speed = new Vector2(moved.X, moved.Z).Length() / seconds;
            if (speed > 50) speed = 0; // Teleports and respawns are not running.
        }
        _lastPlayerFeet = playerFeet;
        _airSeconds = body is { OnGround: false, InFluid: false } ? _airSeconds + seconds : 0;
        _player.Play(PlayerClips(body, speed, _airSeconds));
        _player.LookPitch = Math.Clamp(MathF.Asin(Math.Clamp(-look.Y, -1, 1)), -MaxLookPitch, MaxLookPitch);
        _player.Update(seconds, speed);
    }

    /// <summary>Clips to try for the player figure, best first: fly (no body), swim, fall, run, walk, idle.</summary>
    internal static string[] PlayerClips(PlayerBody? body, float speed, float airSeconds)
    {
        if (body == null) return ["fly", "idle"];
        if (body.InFluid) return ["swim", "walk", "idle"];
        if (airSeconds > 0.15f) return ["fall", "jump", "idle"];
        if (speed > RunSpeed) return ["run", "walk", "idle"];
        if (speed > 0.3f) return ["walk", "idle"];
        return ["idle"];
    }

    /// <summary>Replaces <paramref name="draws"/> with this frame's characters; NPCs are drawn <paramref name="tickAlpha"/> of the way to their next tick.</summary>
    public void FillDraws(List<CharacterDraw> draws, bool showPlayer, Vector3 playerFeet, Vector3 look, float tickAlpha = 1)
    {
        draws.Clear();
        if (showPlayer && _player != null)
            draws.Add(new CharacterDraw(_player.Model, playerFeet, CharacterAnimator.YawOf(look.X, look.Z), _player.Pose));
        Entities.Snapshot(_snapshots, tickAlpha);
        foreach (var entity in _snapshots)
            draws.Add(new CharacterDraw(entity.Model, entity.Feet, entity.Yaw, entity.Pose));
    }
}
