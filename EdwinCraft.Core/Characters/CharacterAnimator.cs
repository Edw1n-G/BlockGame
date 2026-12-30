using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Plays one clip at a time on a <see cref="CharacterModel"/> and computes a model-space matrix per part.
/// Switching clips cross-fades from the last pose over <see cref="FadeSeconds"/>, so changes never pop.
/// </summary>
public sealed class CharacterAnimator
{
    public const float FadeSeconds = 0.15f;

    private readonly (Quaternion Rotation, Vector3 Move)[] _local;
    private readonly (Quaternion Rotation, Vector3 Move)[] _from;
    private float _fade = 1;

    public CharacterModel Model { get; }
    public CharacterClip? Clip { get; private set; }
    /// <summary>Seconds into <see cref="Clip"/>.</summary>
    public float Time { get; private set; }
    /// <summary>Model-space transform of each part (row-vector convention, as System.Numerics), updated by <see cref="Update"/>.</summary>
    public Matrix4x4[] Pose { get; }
    /// <summary>Extra pitch in radians for the model's look part (head following the camera); positive looks down.</summary>
    public float LookPitch { get; set; }
    /// <summary>Whether something is in the right hand: the forearm is held up in every clip that does not use it itself (punching, working; the whole arm of those without elbows).</summary>
    public bool Holding { get; set; }
    /// <summary>How far the forearm is held up, in radians.</summary>
    public const float HoldAngle = 0.9f;
    private readonly int _hand;
    private float _hold;

    public CharacterAnimator(CharacterModel model)
    {
        Model = model;
        _hand = FirstPersonArm.HandPartOf(model);
        _local = new (Quaternion, Vector3)[model.Parts.Count];
        _from = new (Quaternion, Vector3)[model.Parts.Count];
        for (int i = 0; i < _local.Length; i++) _local[i] = _from[i] = (Quaternion.Identity, Vector3.Zero);
        Pose = new Matrix4x4[model.Parts.Count];
        ComputePose();
    }

    /// <summary>Plays the first clip of <paramref name="names"/> the model has; keeps the current clip when it is already that one.
    /// Returns false when the model has none of them.</summary>
    public bool Play(params ReadOnlySpan<string> names)
    {
        foreach (string name in names)
        {
            if (!Model.Clips.TryGetValue(name, out var clip)) continue;
            if (clip == Clip) return true;
            Array.Copy(_local, _from, _local.Length);
            _fade = Clip == null ? 1 : 0;
            Clip = clip;
            Time = 0;
            return true;
        }
        return false;
    }

    /// <summary>Advances time and recomputes <see cref="Pose"/>. <paramref name="moveSpeed"/> (blocks/s) drives clips that have a speed.</summary>
    public void Update(float seconds, float moveSpeed = 0)
    {
        _fade = Math.Min(1, _fade + seconds / FadeSeconds);
        _hold = Math.Clamp(_hold + (Holding && Clip?.Name is not ("punch" or "work") ? seconds : -seconds) / FadeSeconds, 0, 1);
        if (Clip is { } clip)
        {
            float rate = clip.Speed > 0 ? Math.Clamp(moveSpeed / clip.Speed, 0.25f, 3f) : 1;
            Time += seconds * rate;
            Time = clip.Loop ? Time % clip.Length : Math.Min(Time, clip.Length);
        }
        ComputePose();
    }

    /// <summary>Jumps to <paramref name="time"/> in the current clip without cross-fading, and recomputes <see cref="Pose"/>.</summary>
    public void Seek(float time)
    {
        _fade = 1;
        if (Clip is { } clip) Time = clip.Loop ? time % clip.Length : Math.Clamp(time, 0, clip.Length);
        ComputePose();
    }

    private void ComputePose()
    {
        var clip = Clip;
        float time = Time;
        if (clip is { Fps: > 0 }) time = MathF.Floor(time * clip.Fps) / clip.Fps;
        var parts = Model.Parts;
        for (int i = 0; i < parts.Count; i++)
        {
            var rotation = Quaternion.Identity;
            var move = Vector3.Zero;
            if (clip?.Tracks[i] is { } track)
            {
                var (rotate, offset) = track.Sample(time, clip.Length, clip.Loop);
                rotation = Rotation(rotate);
                move = offset;
            }
            if (_fade < 1)
            {
                rotation = Quaternion.Slerp(_from[i].Rotation, rotation, _fade);
                move = Vector3.Lerp(_from[i].Move, move, _fade);
            }
            _local[i] = (rotation, move);
            if (i == Model.LookPart && LookPitch != 0) rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, LookPitch) * rotation;
            if (i == _hand && _hold > 0) rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -HoldAngle * _hold) * rotation;
            var size = i == Model.HeadPart ? Matrix4x4.CreateScale(Model.HeadScale) : Matrix4x4.Identity;
            var local = size * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(parts[i].Pivot + move);
            Pose[i] = parts[i].Parent >= 0 ? local * Pose[parts[i].Parent] : local;
        }
    }

    /// <summary>Degrees (x = pitch, y = yaw, z = roll) to a rotation; roll first, then pitch, then yaw.</summary>
    public static Quaternion Rotation(Vector3 degrees)
    {
        const float toRadians = MathF.PI / 180f;
        return Quaternion.CreateFromYawPitchRoll(degrees.Y * toRadians, degrees.X * toRadians, degrees.Z * toRadians);
    }

    /// <summary>Model-to-world matrix: scale, turn to <paramref name="yaw"/> (radians, 0 faces +Z) and move the feet to <paramref name="feet"/>.</summary>
    public static Matrix4x4 ModelMatrix(CharacterModel model, Vector3 feet, float yaw) =>
        Matrix4x4.CreateScale(model.Scale) * Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(feet);

    /// <summary>Yaw (radians) that faces the horizontal direction (x, z).</summary>
    public static float YawOf(float x, float z) => MathF.Atan2(x, z);
}
