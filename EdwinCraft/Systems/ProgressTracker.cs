using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Player;
using EdwinCraft.Core.Terrain.Persistence;
using EdwinCraft.Player;
using static EdwinCraft.Core.Content.UiText;

namespace EdwinCraft.Systems;

/// <summary>Watches the player for <see cref="PlayerProgress"/>, tells them about reached goals and saves it with the world.</summary>
public sealed class ProgressTracker : IGameFeature
{
    public static int Order => 80;

    public static IGameSystem? Create(GameWorld game) => new ProgressTracker(game.Player, game.Registry, game.SaveFolder, game.Host.TryShowNotice);

    private const double SecondsBetweenLooks = 0.25;

    private readonly PlayerCharacter _player;
    private readonly string? _directory;
    private readonly Func<string, bool> _tryShow;
    private readonly Queue<string> _messages = [];
    private Vector3? _lastPosition;
    private double _sinceLook;
    private bool _welcomed;

    public PlayerProgress Progress { get; }

    /// <param name="directory">The world's folder, or null when nothing is saved.</param>
    /// <param name="tryShow">Shows a short message to the player; false while another one is still up.</param>
    public ProgressTracker(PlayerCharacter player, BlockRegistry registry, string? directory, Func<string, bool> tryShow)
    {
        (_player, _directory, _tryShow) = (player, directory, tryShow);
        var saved = directory == null ? null : ProgressSave.TryLoad(directory);
        Progress = new PlayerProgress(Goals.Load(registry), saved?.Stats, saved?.Goals);

        player.BlockBroken += (_, _) => { if (player.IsWalking) Progress.Stats.BlocksBroken++; };
        player.BlockPlaced += (_, block) =>
        {
            if (!player.IsWalking) return;
            Progress.Stats.BlocksPlaced++;
            Tell(Progress.Did(GoalKind.Placed, block));
        };
        player.Ate += food =>
        {
            Progress.Stats.Eaten++;
            Tell(Progress.Did(GoalKind.Eaten, food));
        };
        player.Slept += () => Tell(Progress.Did(GoalKind.Slept, registry.GetRoleBlock(BlockRoles.Bed)));
        player.Respawned += () =>
        {
            Progress.Stats.Deaths++;
            Progress.Stats.SecondsAlive = 0;
            _lastPosition = null;
        };
        // Crossing the border of a round world is no long way.
        player.Wrapped += _ => _lastPosition = null;
    }

    public void Tick(double seconds)
    {
        Progress.Stats.PlaySeconds += seconds;
        Progress.Stats.SecondsAlive += seconds;
        CountWay();
        if (_messages.TryPeek(out string? message) && _tryShow(message)) _messages.Dequeue();
        if ((_sinceLook += seconds) < SecondsBetweenLooks) return;
        _sinceLook = 0;
        if (!_player.IsWalking) return;
        Tell(Progress.Look(_player.Inventory));
        Welcome();
    }

    private void CountWay()
    {
        if (!_player.IsWalking)
        {
            _lastPosition = null;
            return;
        }
        var position = _player.Camera.Position;
        if (_lastPosition is { } last) Progress.Stats.AddStep(position.X - last.X, position.Z - last.Z);
        _lastPosition = position;
    }

    /// <summary>Names the first goal to someone who starts from nothing.</summary>
    private void Welcome()
    {
        if (_welcomed) return;
        _welcomed = true;
        if (Progress.ReachedIds.Count == 0 && Progress.Next is { } first) _messages.Enqueue(T("goals.first", T(first.TitleKey)));
    }

    private void Tell(IReadOnlyList<Goal> reached)
    {
        // An old world can reach many at once.
        if (reached.Count == 1) _messages.Enqueue(T("goals.reached", T(reached[0].TitleKey)));
        else if (reached.Count > 1) _messages.Enqueue(T("goals.reached_many", reached.Count));
        if (reached.Count > 0 && Progress.Next == null) _messages.Enqueue(T("goals.all_reached"));
    }

    public void Save()
    {
        if (_directory != null) ProgressSave.From(Progress).TrySave(_directory);
    }
}
