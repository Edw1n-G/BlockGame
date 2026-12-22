using System.Numerics;

namespace EdwinCraft.Core.Player;

/// <summary>
/// How the first-person hand moves: it bobs with the steps, lags behind quick turns, swings while hitting and dips out
/// of view to change the held block. Pure logic, advanced once per frame; units are blocks and radians in view space
/// (X right, Y up).
/// </summary>
public sealed class HandMotion
{
    /// <summary>Seconds of one swing.</summary>
    public const float SwingSeconds = 0.3f;
    /// <summary>Seconds to lower the hand for a change of block, and again to raise it.</summary>
    public const float LowerSeconds = 0.12f;
    /// <summary>Blocks walked per left-right bob.</summary>
    public const float StrideBlocks = 4f;
    public const float BobWidth = 0.022f, BobHeight = 0.016f;
    /// <summary>Most the hand trails behind a turn, in blocks.</summary>
    public const float MaxLag = 0.05f;
    private const float LagPerDegree = 0.004f, LagReturn = 10f, BobReturn = 8f;

    private float _swing = 1, _walked, _bobStrength;
    private Vector2? _look;
    private Vector2 _lag;
    private bool _started;

    /// <summary>The block in the hand now; follows the selected one while the hand is out of view. 0 is an empty hand.</summary>
    public ushort Block { get; private set; }
    /// <summary>1 with the hand up, 0 while it is out of view.</summary>
    public float Raised { get; private set; }
    /// <summary>0 to 1 through a swing; 0 when there is none.</summary>
    public float Swing => _swing < 1 ? _swing : 0;
    /// <summary>Offset of the hand from its resting place by steps and turns.</summary>
    public Vector2 Offset { get; private set; }

    /// <summary>Starts a swing, unless one is still in its first half.</summary>
    public void Hit()
    {
        if (_swing >= 0.5f) _swing = 0;
    }

    /// <param name="block">The selected block, 0 when there is none to hold.</param>
    /// <param name="groundSpeed">Blocks per second along the ground; 0 while flying, falling or swimming.</param>
    /// <param name="lookDegrees">Yaw and pitch of the view.</param>
    /// <param name="hitting">Whether the player keeps hitting something (mining); swings then follow each other.</param>
    public void Update(float seconds, ushort block, float groundSpeed, Vector2 lookDegrees, bool hitting)
    {
        if (seconds <= 0) return;
        if (_swing < 1) _swing += seconds / SwingSeconds;
        if (hitting && _swing >= 1) _swing = 0;

        if (!_started) (Block, _started) = (block, true);
        Raised = Math.Clamp(Raised + (block == Block ? seconds : -seconds) / LowerSeconds, 0, 1);
        if (Raised == 0) Block = block;

        _walked = (_walked + groundSpeed * seconds) % StrideBlocks;
        _bobStrength += (Math.Clamp(groundSpeed / 5f, 0, 1) - _bobStrength) * Math.Min(1, BobReturn * seconds);
        float phase = _walked / StrideBlocks * MathF.Tau;
        var bob = new Vector2(MathF.Sin(phase) * BobWidth, -MathF.Abs(MathF.Cos(phase)) * BobHeight) * _bobStrength;

        var turned = lookDegrees - (_look ?? lookDegrees);
        _look = lookDegrees;
        turned.X -= 360 * MathF.Round(turned.X / 360);
        _lag = _lag * MathF.Exp(-LagReturn * seconds) - turned * LagPerDegree;
        if (_lag.Length() > MaxLag) _lag *= MaxLag / _lag.Length();
        Offset = bob + _lag;
    }
}
