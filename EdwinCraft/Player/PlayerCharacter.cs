using EdwinCraft.Core.Player;
using EdwinCraft.Core.Blocks;
using EdwinCraft.Core.Common;
using EdwinCraft.Graphics.UI;
using EdwinCraft.Input;
using EdwinCraft.Core.PhysicsSystem;
using EdwinCraft.Core.Terrain;
using System.Numerics;

namespace EdwinCraft.Player;

/// <summary>Owns the player camera, chunk-change events, and block interactions.</summary>
public class PlayerCharacter : IDisposable
{
    private static ushort DefaultPlaceBlockId => BlockDefinitionLoader.GetBlockId("core:dirt");

    private readonly World? _world;
    private readonly Physics? _physics;

    public Camera Camera { get; }

    /// <summary>Present while walking; null while flying.</summary>
    public PlayerBody? Body { get; private set; }
    public bool IsWalking => Body != null;

    public event Action<ChunkCoord>? OnChunkChanged;
    private ChunkCoord _currentChunkCoord;

    public PlayerCharacter(Vector3 spawnPosition,InputManager inputManager, World? world = null, Physics? physics = null)
    {
        _world = world;
        _physics = physics;
        Camera = new Camera(spawnPosition);
        _currentChunkCoord = Camera.GetChunkCoord(Camera.Position);
        UIManager.OnRenderDistanceChanged += ForceChunkUpdate;
        BindActions(inputManager);
    }

    /// <summary>Raises a chunk-change notification even when the player has not moved.</summary>
    public void ForceChunkUpdate()
    {
        _currentChunkCoord = Camera.GetChunkCoord(Camera.Position);
        OnChunkChanged?.Invoke(_currentChunkCoord);
    }

    public void Dispose() => UIManager.OnRenderDistanceChanged -= ForceChunkUpdate;

    /// <summary>Switches between free flight and walking with gravity and collision.</summary>
    public void ToggleWalkMode()
    {
        if (Body != null) { Body = null; return; }
        Func<int, int, int, bool> isSolid = _world != null ? _world.IsSolidForMovement : World.Current.IsSolidForMovement;
        Body = new PlayerBody(Camera.Position - new Vector3(0, PlayerBody.EyeHeight, 0), isSolid);
    }

    /// <summary>Advances the walking body and moves the camera to its eyes.</summary>
    public void Walk(float seconds, Vector2 horizontalVelocity, bool jump)
    {
        if (Body is not { } body) return;
        body.Step(seconds, horizontalVelocity, jump);
        SetPosition(body.EyePosition);
    }

    /// <summary>Moves relative to the horizontal look direction and raises chunk-change events when needed.</summary>
    public void Move(Vector3 direction)
    {
        // Horizontal movement follows yaw without inheriting camera pitch.
        Vector3 groundedFront = Vector3.Normalize(new Vector3(Camera.Front.X, 0, Camera.Front.Z));

        SetPosition(Camera.Position + groundedFront * direction.Z + Camera.Right * direction.X + Camera.GlobalUp * direction.Y);
    }

    /// <summary>Places the camera at a world position and raises chunk-change events when needed.</summary>
    public void SetPosition(Vector3 position)
    {
        Camera.Position = position;
        ChunkCoord newChunk = Camera.GetChunkCoord(Camera.Position);
        if (newChunk != _currentChunkCoord)
        {
            _currentChunkCoord = newChunk;
            OnChunkChanged?.Invoke(_currentChunkCoord);
        }
    }

    private void BindActions(InputManager inputManager)
    {
        inputManager.SetActionBindings(Actions.DestroyBlock, DestroyBlock);
        inputManager.SetActionBindings(Actions.PlaceBlock, PlaceBlock);
        inputManager.SetActionBindings(Actions.ToggleWalkMode, ToggleWalkMode);
    }

    private void DestroyBlock()
    {
        BlockResult hit = _physics != null
            ? _physics.CastRay(MathHelper.ToGeneric(Camera.Position), MathHelper.ToGeneric(Camera.Front), 5.0f)
            : Physics.Raycast(MathHelper.ToGeneric(Camera.Position), MathHelper.ToGeneric(Camera.Front), 5.0f);

        if (hit.Hit)
        {
            if (_world != null)
            {
                _world.SetBlock(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z, 0);
            }
            else
            {
                World.ModifyBlock(hit.HitPosition.X, hit.HitPosition.Y, hit.HitPosition.Z, 0);
            }
        }
    }

    private void PlaceBlock()
    {
        BlockResult hit = _physics != null
            ? _physics.CastRay(MathHelper.ToGeneric(Camera.Position), MathHelper.ToGeneric(Camera.Front), 5.0f)
            : Physics.Raycast(MathHelper.ToGeneric(Camera.Position), MathHelper.ToGeneric(Camera.Front), 5.0f);

        if (hit.Hit)
        {
            // Place the block on the outside of the entered face.
            int placeX = hit.HitPosition.X + hit.HitNormal.X;
            int placeY = hit.HitPosition.Y + hit.HitNormal.Y;
            int placeZ = hit.HitPosition.Z + hit.HitNormal.Z;
            // Walking players cannot place a block inside themselves.
            if (Body?.Overlaps(placeX, placeY, placeZ) == true) return;

            if (_world != null)
            {
                _world.SetBlock(placeX, placeY, placeZ, DefaultPlaceBlockId);
            }
            else
            {
                World.ModifyBlock(placeX, placeY, placeZ, DefaultPlaceBlockId);
            }
        }
    }
}
