using System.Numerics;
using EdwinCraft.Core.Terrain;
using EdwinCraft.Graphics;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// The three views of the player: first person (the player's own camera), third person (F5, behind the eyes and kept
/// in front of terrain) and the debug camera (F1, flies freely; culling and LOD stay on the player camera, so it shows
/// what the player's view loads).
/// </summary>
public sealed class CameraRig : IGameFeature
{
    public static int Order => 170;
    public static bool Essential => true;

    public static IGameSystem? Create(GameWorld game) => new CameraRig(game.Player.Camera, game.Renderer, game.Movement, game.World, game.Input);

    /// <summary>Distance of the third-person camera behind the eyes, shortened in front of terrain.</summary>
    public const float ThirdPersonDistance = 4f;

    private readonly Camera _player;
    private readonly Renderer _renderer;
    private readonly PlayerMovement _movement;
    private readonly World _world;

    /// <summary>Camera behind the player while third person is on; null in first person.</summary>
    public Camera? ThirdPerson { get; private set; }
    /// <summary>The free debug camera while it is on.</summary>
    public Camera? Debug { get; private set; }
    /// <summary>The camera the picture is taken from.</summary>
    public Camera Viewer => Debug ?? ThirdPerson ?? _player;

    public CameraRig(Camera player, Renderer renderer, PlayerMovement movement, World world, InputManager input)
    {
        _player = player;
        _renderer = renderer;
        _movement = movement;
        _world = world;
        input.SetActionBindings(Actions.ToggleDebugCamera, ToggleDebug);
        input.SetActionBindings(Actions.ToggleThirdPerson, ToggleThirdPerson);
    }

    /// <summary>How far behind the eyes the camera can go (up to <see cref="ThirdPersonDistance"/>) and stay 0.3 blocks clear of solid blocks.</summary>
    internal static float ThirdPersonDistanceFor(Vector3 eye, Vector3 back, Func<int, int, int, bool> isSolid)
    {
        const float step = 0.1f, margin = 0.3f;
        float distance = 0;
        while (distance + step <= ThirdPersonDistance + 1e-4f)
        {
            var p = eye + back * (distance + step + margin);
            if (isSolid((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y), (int)MathF.Floor(p.Z))) break;
            distance += step;
        }
        return distance;
    }

    private void ToggleThirdPerson()
    {
        if (Debug != null) return; // The debug camera already shows the player from outside.
        if (ThirdPerson == null)
        {
            ThirdPerson = new Camera(_player.Position) { AspectRatio = _player.AspectRatio };
            _renderer.SetCamera(ThirdPerson);
        }
        else
        {
            _player.AspectRatio = ThirdPerson.AspectRatio; // The window may have been resized meanwhile.
            ThirdPerson = null;
            _renderer.SetCamera(_player);
        }
    }

    /// <summary>Places the third-person camera behind the player's eyes, in front of any terrain in between.</summary>
    public void BeforeRender(Camera viewer, bool paused)
    {
        if (ThirdPerson is not { } camera) return;
        var eye = _player.Position;
        var back = -_player.Front;
        camera.Position = eye + back * ThirdPersonDistanceFor(eye, back, _world.IsSolidForMovement);
        camera.Front = _player.Front;
        camera.Yaw = _player.Yaw;
        camera.Pitch = _player.Pitch;
    }

    private void ToggleDebug()
    {
        if (ThirdPerson != null) ToggleThirdPerson();
        if (Debug == null)
        {
            Debug = new Camera(_player.Position) { Front = _player.Front, Pitch = _player.Pitch, Yaw = _player.Yaw };
            // Only the view moves: the renderer keeps culling with the player camera, so the debug camera shows
            // exactly what the player's frustum and LOD selection keep, from outside (with the frustum outlined).
            _movement.SetActiveCamera(Debug);
        }
        else
        {
            _movement.UsePlayerCamera();
            Debug = null;
        }
        _renderer.ViewCamera = Debug;
    }
}
