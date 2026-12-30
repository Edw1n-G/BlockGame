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
    /// <summary>Horizontal speed (blocks/s) above which the player figure runs instead of walking.</summary>
    public const float RunSpeed = 6.5f;
    /// <summary>Most the head follows the look pitch, in radians.</summary>
    public const float MaxLookPitch = 0.7f;

    private readonly CharacterAnimator? _player;
    // Other players on a server, by player id: their animator, where they were last frame and where they are now.
    private readonly Dictionary<int, (CharacterAnimator Animator, Vector3 Feet, float Yaw)> _remote = new();
    private Vector3? _lastPlayerFeet;
    private float _punchLeft;
    // Remote players' punch animations and hit flashes (seconds left / 0..1), by player id.
    private readonly Dictionary<int, float> _remotePunch = new(), _remoteFlash = new();

    /// <summary>Seconds the punch clip plays.</summary>
    public const float PunchSeconds = 0.36f;

    /// <summary>Plays the punch on the player's figure.</summary>
    public void Punch() => _punchLeft = PunchSeconds;

    /// <summary>A remote player punched (shows the clip) or was hit (flashes red).</summary>
    public void RemotePunch(int playerId) => _remotePunch[playerId] = PunchSeconds;
    public void RemoteHurt(int playerId) => _remoteFlash[playerId] = 1;

    /// <summary>Feet of every remote player figure, by id, for aiming punches.</summary>
    public IEnumerable<(int Id, Vector3 Feet)> RemoteFeet => _remote.Select(r => (r.Key, r.Value.Feet));
    /// <summary>Feet and held block of every remote player, by id.</summary>
    public IEnumerable<(int Id, Vector3 Feet, ushort Held)> RemoteHands => _remote.Select(r => (r.Key, r.Value.Feet, _remoteHeld.GetValueOrDefault(r.Key)));
    private float _airSeconds;

    /// <summary>The block in the player's hand, for the player's figure; null or 0 for none.</summary>
    public Func<ushort>? PlayerHolds { get; set; }
    private readonly Dictionary<int, ushort> _remoteHeld = new();

    private readonly Func<ushort, bool> _isFood;

    public NpcPopulation? Npcs { get; }
    /// <summary>Every moving character but the local player (NPCs now, remote players later).</summary>
    public EntityWorld Entities { get; } = new();
    // The NPCs of a server, by its ids; they are in Entities too.
    private readonly Dictionary<int, RemoteNpc> _shared = [];
    private readonly List<EntitySnapshot> _snapshots = [];

    /// <summary>On a server that moves the NPCs: where they are now. Null (also after the connection ended) leaves them to this game.</summary>
    public Func<IEnumerable<NpcState>?>? ServerNpcs { get; set; }

    /// <summary>A server's NPC was hit: it flashes red.</summary>
    public RemoteNpc? HurtShared(int serverId)
    {
        var npc = _shared.GetValueOrDefault(serverId);
        npc?.Hurt();
        return npc;
    }
    public IReadOnlyDictionary<string, CharacterModel> Models { get; }

    /// <param name="biomeAt">Biome of a column, for each kind's spawn biomes; null spawns every kind everywhere.</param>
    /// <param name="isNight">Whether it is night now, for day and night kinds; null counts as day.</param>
    /// <param name="housesNear">Houses that get a person each; see <see cref="NpcPopulation"/>.</param>
    /// <param name="timeOfDay">What the day of people in villages follows; see <see cref="NpcPopulation"/>.</param>
    /// <param name="valuesAt">What a column of a planet is like; see <see cref="NpcPopulation"/>.</param>
    /// <param name="badWeather">Whether it rains or snows on a place; see <see cref="NpcPopulation"/>.</param>
    public CharacterCast(IReadOnlyDictionary<string, CharacterModel> models, World world, BlockRegistry registry,
        Func<int, int, EdwinCraft.Core.Terrain.Generation.Biome>? biomeAt = null, Func<bool>? isNight = null,
        Func<Vector3, float, IEnumerable<Residence>>? housesNear = null, Func<Vector3, bool>? badWeather = null, Func<float>? timeOfDay = null,
        Func<int, int, EdwinCraft.Core.Terrain.Planet.LocalValues>? valuesAt = null)
    {
        Models = models;
        _isFood = registry.IsFodder;
        if (models.TryGetValue(CharacterModel.PlayerName, out var playerModel)) _player = new CharacterAnimator(playerModel);
        var kinds = CharacterModel.NpcKinds(models);
        if (kinds.Count == 0) return;
        // NPCs do not spawn on tree crowns.
        ushort leaves = registry.GetRoleBlock(BlockRoles.Leaves);
        Npcs = new NpcPopulation(kinds, world.IsSolidForMovement, world.IsFluid,
            (x, y, z) => world.Provider.GetChunkData(EdwinCraft.Core.Terrain.ChunkData.WorldToChunkCoord(x, y, z)) != null
                && world.IsSolidForMovement(x, y, z) && (leaves == 0 || world.GetBlockAt(x, y, z) != leaves),
            entities: Entities,
            // People open doors (DoorSwings shows it); animals stay out.
            isSolidForPeople: (x, y, z) => world.IsSolidForMovement(x, y, z) && !registry.IsDoor(world.GetBlockAt(x, y, z)), biomeAt: biomeAt, isNight: isNight, housesNear: housesNear, badWeather: badWeather, shapeAt: world.ShapeAt, timeOfDay: timeOfDay, valuesAt: valuesAt)
        {
            Lay = (x, y, z, name) =>
            {
                if (!world.Provider.IsChunkLoaded(EdwinCraft.Core.Terrain.ChunkData.WorldToChunkCoord(x, y, z)) || world.GetBlockAt(x, y, z) != 0
                    || !registry.TryGetBlockId(name, out ushort laid)) return false;
                world.SetBlock(x, y, z, laid);
                return true;
            }
        };
    }

    /// <summary>
    /// Advances the NPCs (movement, animation, spawning) on the simulation tick; <paramref name="onVoice"/> gets NPCs
    /// that call out. Drawing interpolates between ticks (<see cref="FillDraws"/>).
    /// </summary>
    public void Tick(float seconds, Vector3 playerFeet, bool npcsEnabled, Action<Entity>? onVoice = null)
    {
        var shared = npcsEnabled ? ServerNpcs?.Invoke() : null;
        FollowServer(shared ?? []);
        if (Npcs != null)
        {
            if (npcsEnabled && shared == null) Npcs.Update(seconds, [playerFeet], [_isFood(PlayerHolds?.Invoke() ?? 0)]);
            else Npcs.Clear();
        }
        Entities.Tick(seconds);
        foreach (var npc in Entities.All)
            if (npc.TakeVoiceCue(seconds, playerFeet)) onVoice?.Invoke(npc);
    }

    private void FollowServer(IEnumerable<NpcState> states)
    {
        var seen = new HashSet<int>();
        foreach (var state in states)
        {
            // A kind this game has no file for stays invisible.
            if (state.Kind == CharacterModel.PlayerName || !Models.TryGetValue(state.Kind, out var model)) continue;
            seen.Add(state.Id);
            if (_shared.TryGetValue(state.Id, out var known)) known.Follow(state);
            else _shared[state.Id] = Entities.Add(new RemoteNpc(model, state));
        }
        if (seen.Count == _shared.Count) return;
        foreach (int gone in _shared.Keys.Where(id => !seen.Contains(id)).ToList())
        {
            Entities.Remove(_shared[gone]);
            _shared.Remove(gone);
        }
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
        _punchLeft = Math.Max(0, _punchLeft - seconds);
        if (_punchLeft > 0) _player.Play("punch");
        else _player.Play(PlayerClips(body, speed, _airSeconds));
        _player.LookPitch = Math.Clamp(MathF.Asin(Math.Clamp(-look.Y, -1, 1)), -MaxLookPitch, MaxLookPitch);
        _player.Holding = (PlayerHolds?.Invoke() ?? 0) != 0;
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

    /// <summary>
    /// Updates the other players on a server from their interpolated states (feet, view yaw, walking, block in the hand): each gets the
    /// player figure, animated from how far it moved; players no longer listed are removed.
    /// </summary>
    public void UpdateRemotePlayers(float seconds, IReadOnlyList<(int Id, Vector3 Feet, float YawDegrees, bool Walking, ushort Held)> players)
    {
        if (_player == null) return;
        var seen = new HashSet<int>();
        foreach (var (id, feet, yawDegrees, walking, held) in players)
        {
            seen.Add(id);
            float yaw = yawDegrees * (MathF.PI / 180f);
            float figureYaw = CharacterAnimator.YawOf(MathF.Cos(yaw), MathF.Sin(yaw));
            if (!_remote.TryGetValue(id, out var remote)) remote = (new CharacterAnimator(_player.Model), feet, figureYaw);
            float speed = seconds > 0 ? new Vector2(feet.X - remote.Feet.X, feet.Z - remote.Feet.Z).Length() / seconds : 0;
            if (speed > 50) speed = 0;
            float punch = _remotePunch.GetValueOrDefault(id);
            if (punch > 0) { _remotePunch[id] = punch - seconds; remote.Animator.Play("punch"); }
            else remote.Animator.Play(!walking ? ["fly", "idle"] : speed > RunSpeed ? ["run", "walk", "idle"] : speed > 0.3f ? ["walk", "idle"] : ["idle"]);
            if (_remoteFlash.TryGetValue(id, out float flash)) _remoteFlash[id] = Math.Max(0, flash - seconds * 3);
            _remoteHeld[id] = held;
            remote.Animator.Holding = held != 0;
            remote.Animator.Update(seconds, speed);
            _remote[id] = (remote.Animator, feet, figureYaw);
        }
        foreach (int gone in _remote.Keys.Where(id => !seen.Contains(id)).ToList()) _remote.Remove(gone);
    }

    /// <summary>Asked for more figures to draw, with how far the frame is between two ticks (0 to 1).</summary>
    public List<Action<List<CharacterDraw>, float>> MoreDraws { get; } = [];

    /// <summary>Replaces <paramref name="draws"/> with this frame's characters; NPCs are drawn <paramref name="tickAlpha"/> of the way to their next tick.</summary>
    /// <param name="showPlayer">Whether the player's own figure is seen; in first person only its shadow is.</param>
    public void FillDraws(List<CharacterDraw> draws, bool showPlayer, Vector3 playerFeet, Vector3 look, float tickAlpha = 1)
    {
        draws.Clear();
        if (_player != null)
            draws.Add(new CharacterDraw(_player.Model, playerFeet, CharacterAnimator.YawOf(look.X, look.Z), _player.Pose, Held: PlayerHolds?.Invoke() ?? 0, Hidden: !showPlayer));
        foreach (var (id, remote) in _remote)
            draws.Add(new CharacterDraw(remote.Animator.Model, remote.Feet, remote.Yaw, remote.Animator.Pose, _remoteFlash.GetValueOrDefault(id), Held: _remoteHeld.GetValueOrDefault(id)));
        Entities.Snapshot(_snapshots, tickAlpha);
        foreach (var entity in _snapshots)
            draws.Add(new CharacterDraw(entity.Model, entity.Feet, entity.Yaw, entity.Pose, entity.Flash, entity.Lying, entity.Held));
        foreach (var more in MoreDraws) more(draws, tickAlpha);
    }
}
