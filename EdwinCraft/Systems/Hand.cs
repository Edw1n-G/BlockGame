using System.Numerics;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Characters;
using EdwinCraft.Core.Player;
using EdwinCraft.Graphics;
using EdwinCraft.Graphics.Passes;
using EdwinCraft.Input;
using EdwinCraft.Player;
using Silk.NET.OpenGL;

namespace EdwinCraft.Systems;

/// <summary>
/// The player's hand in first person with the selected block in it: swings while the break button is held and when a
/// block is placed. A walking player holds only blocks they have.
/// </summary>
public sealed class Hand : IGameSystem
{
    private readonly PlayerCharacter _player;
    private readonly InputManager _input;
    private readonly HandMotion _motion = new();
    private readonly HandPass _pass;
    private Vector3? _lastEye;

    public Hand(GL gl, PlayerCharacter player, InputManager input, CharacterModel? figure, Renderer renderer, BlockRegistry blocks)
    {
        _player = player;
        _input = input;
        _pass = new HandPass(gl, figure, _motion, blocks);
        renderer.AddPass(_pass);
        player.BlockPlaced += OnPlaced;
    }

    private void OnPlaced(Vector3 position, ushort block) => _motion.Hit();

    public void Update(float seconds)
    {
        var eye = _player.Camera.Position;
        var moved = eye - (_lastEye ?? eye);
        _lastEye = eye;
        float speed = seconds > 0 && _player.Body is { OnGround: true } ? new Vector2(moved.X, moved.Z).Length() / seconds : 0;
        // A jump of the position (respawn, world wrap) is no step.
        if (speed > 20) speed = 0;
        ushort selected = _player.SelectedBlockId;
        ushort held = _player.IsWalking && _player.Inventory.Count(selected) == 0 ? (ushort)0 : selected;
        bool hitting = _player.InteractionEnabled && _input.IsActionPressed(Actions.DestroyBlock);
        _motion.Update(seconds, held, speed, new Vector2(_player.Camera.Yaw, _player.Camera.Pitch), hitting);
    }

    public void BeforeRender(Camera viewer, bool paused)
    {
        _pass.Visible = ReferenceEquals(viewer, _player.Camera);
        _pass.AspectRatio = viewer.AspectRatio;
    }

    public void Exit() => _player.BlockPlaced -= OnPlaced;
}
