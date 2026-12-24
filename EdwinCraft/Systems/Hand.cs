using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Player;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Graphics.Vulkan;
using EdwinCraft.Input;
using EdwinCraft.Player;

namespace EdwinCraft.Systems;

/// <summary>
/// The player's hand in first person with the selected block in it: swings while the break button is held and when a
/// block is placed. A walking player holds only blocks they have.
/// </summary>
public sealed class Hand : IGameFeature
{
    public static int Order => 150;

    public static IGameSystem? Create(GameWorld game) => new Hand(game.Gpu, game.Player, game.Input,
        game.Characters.Models.GetValueOrDefault(CharacterModel.PlayerName), game.Renderer, game.Registry);

    private readonly PlayerCharacter _player;
    private readonly InputManager _input;
    private readonly HandMotion _motion = new();
    private readonly HandPass _pass;
    private readonly Renderer _renderer;
    private Vector3? _lastEye;

    public Hand(Gpu gpu, PlayerCharacter player, InputManager input, CharacterModel? figure, Renderer renderer, BlockRegistry blocks)
    {
        _player = player;
        _input = input;
        _renderer = renderer;
        _pass = new HandPass(gpu, figure, _motion, blocks);
        renderer.AddPass(_pass);
        player.BlockPlaced += OnPlaced;
        player.Ate += OnAte;
    }

    private void OnPlaced(Vector3 position, ushort block) => _motion.Hit();
    private void OnAte(ushort block) => _motion.Hit();

    public void Update(float seconds)
    {
        var eye = _player.Camera.Position;
        var moved = eye - (_lastEye ?? eye);
        _lastEye = eye;
        float speed = seconds > 0 && _player.Body is { OnGround: true } ? new Vector2(moved.X, moved.Z).Length() / seconds : 0;
        // A jump of the position (respawn, world wrap) is no step.
        if (speed > 20) speed = 0;
        bool hitting = _player.InteractionEnabled && _input.IsActionPressed(Actions.DestroyBlock);
        _motion.Update(seconds, _player.SelectedBlockId, speed, new Vector2(_player.Camera.Yaw, _player.Camera.Pitch), hitting);
    }

    public void BeforeRender(Camera viewer, bool paused)
    {
        _pass.Visible = ReferenceEquals(viewer, _player.Camera);
        _pass.AspectRatio = viewer.AspectRatio;
        _pass.CarriedLight = _renderer.CarriedLightAtEyes;
    }

    public void Exit()
    {
        _player.BlockPlaced -= OnPlaced;
        _player.Ate -= OnAte;
    }
}
