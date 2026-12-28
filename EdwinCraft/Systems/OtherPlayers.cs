using System.Numerics;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Networking;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>A name over a player's head.</summary>
/// <param name="At">Place on the screen, from (0, 0) at the upper left to (1, 1).</param>
/// <param name="Distance">Blocks from the camera.</param>
public readonly record struct NameTag(string Name, Vector2 At, float Distance);

/// <summary>
/// Who else is on the server, for the screen: the names over the heads of players in sight, and the list of everyone.
/// Names stay hidden behind blocks, so they do not give away who is hiding.
/// </summary>
/// <param name="players">The others as they are shown now: id and feet.</param>
/// <param name="fieldOfView">The vertical field of view of this frame's picture in degrees.</param>
/// <param name="blocked">Whether blocks hide the second point from the first.</param>
public sealed class OtherPlayers(Func<int?> self, Func<IEnumerable<(int Id, Vector3 Feet)>> players, Func<float> fieldOfView,
    Func<Vector3, Vector3, bool> blocked) : IGameFeature
{
    public static int Order => 40;

    public static IGameSystem? Create(GameWorld game)
    {
        if (game.Multiplayer is not { } server) return null;
        var renderer = game.Renderer;
        var others = new OtherPlayers(() => server.PlayerId, () => server.Others,
            () => game.Settings.FieldOfView * (renderer.Zoomed ? Renderer.ZoomFactor : 1 + Renderer.SprintFovBoost * renderer.SprintFovBlend),
            (from, to) => game.Engine.Raycaster.CastBlockRay(MathHelper.ToGeneric(from), MathHelper.ToGeneric(to - from), Vector3.Distance(from, to)).Hit);
        server.PlayersChanged += others.OnPlayers;
        return others;
    }

    public void FillHud(HudState hud) => hud.OtherPlayers = this;

    /// <summary>Names are shown up to this many blocks away.</summary>
    public const float MaxDistance = 48;
    /// <summary>Height of a name above the feet.</summary>
    private const float NameHeight = 1.95f;

    private readonly List<NameTag> _tags = new();
    private readonly Dictionary<int, float> _distances = new();
    private IReadOnlyList<(int PlayerId, string Name)> _names = [];

    /// <summary>The names to draw in this frame, the farthest first.</summary>
    public IReadOnlyList<NameTag> Tags => _tags;

    public void OnPlayers(PlayerListPacket list) => _names = list.Players;

    /// <summary>Everyone on the server by name, with the blocks to them; null for this player and for places not known yet.</summary>
    public IReadOnlyList<(string Name, float? Distance, bool Self)> Everyone =>
        [.. _names.Select(p => (p.Name, _distances.TryGetValue(p.PlayerId, out float d) ? d : (float?)null, p.PlayerId == self())).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)];

    public void BeforeRender(Camera viewer, bool paused)
    {
        _tags.Clear();
        _distances.Clear();
        foreach (var (id, shown) in players())
        {
            var feet = WorldWrap.NearestImage(shown, viewer.Position);
            float distance = _distances[id] = Vector3.Distance(feet, viewer.Position);
            if (distance > MaxDistance || _names.FirstOrDefault(p => p.PlayerId == id).Name is not { } name) continue;
            var over = feet + new Vector3(0, NameHeight, 0);
            if (Project(viewer, fieldOfView(), over) is { } at && !blocked(viewer.Position, feet + new Vector3(0, Core.PhysicsSystem.PlayerBody.EyeHeight, 0)))
                _tags.Add(new NameTag(name, at, distance));
        }
        _tags.Sort((a, b) => b.Distance.CompareTo(a.Distance));
    }

    /// <summary>Where a point is on the screen; null behind the camera or outside the picture.</summary>
    internal static Vector2? Project(Camera camera, float fieldOfView, Vector3 point)
    {
        var to = point - camera.Position;
        float depth = Vector3.Dot(to, camera.Front);
        if (depth < 0.1f) return null;
        float half = MathF.Tan(fieldOfView * MathF.PI / 360);
        var at = new Vector2(0.5f + Vector3.Dot(to, camera.Right) / (depth * half * camera.AspectRatio) / 2, 0.5f - Vector3.Dot(to, camera.Up) / (depth * half) / 2);
        return at is { X: >= 0 and <= 1, Y: >= 0 and <= 1 } ? at : null;
    }
}
