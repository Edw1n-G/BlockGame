using System.Numerics;
using EdwinCraft.Core.Characters;

namespace EdwinCraft.Core.Giants;

/// <summary>
/// Puts the model of a giant together: the clip moves the trunk, head and arms, the legs reach for their feet. The result is
/// in the model's size but already turned like the giant, relative to its place, so that a foot that stands does not
/// move when a renderer blends two of these poses.
/// </summary>
public sealed class GiantPose
{
    private readonly GiantKind _kind;
    private readonly CharacterAnimator _animator;
    // Which parts hang on the trunk only through a leg; those follow the leg.
    private readonly GiantLegKind?[] _legOf;

    public Matrix4x4[] Parts { get; private set; }
    /// <summary>The pose of the tick before.</summary>
    public Matrix4x4[] Before { get; private set; }

    public GiantPose(GiantKind kind)
    {
        _kind = kind;
        _animator = new CharacterAnimator(kind.Model);
        _animator.Play("idle");
        Parts = [.. _animator.Pose];
        Before = [.. _animator.Pose];
        _legOf = new GiantLegKind?[kind.Model.Parts.Count];
        foreach (var leg in kind.Legs)
        {
            _legOf[leg.Upper] = _legOf[leg.Lower] = leg;
            if (leg.Sole >= 0) _legOf[leg.Sole] = leg;
        }
    }

    public void Play(string clip) => _animator.Play(clip, "idle");
    public void Restart(string clip)
    {
        // The same attack twice in a row starts over.
        _animator.Play("idle");
        _animator.Play(clip, "idle");
    }
    public float Look { set => _animator.LookPitch = value; }

    /// <summary>The turn of the trunk: tilted, then facing <paramref name="yaw"/>.</summary>
    public static Quaternion Facing(float yaw, float pitch, float roll) => Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);

    /// <summary>A point of the resting model as it is in the world when the trunk is at <paramref name="root"/>.</summary>
    public static Vector3 InWorld(GiantKind kind, Vector3 point, Vector3 root, Quaternion facing) =>
        root + Vector3.Transform((point - kind.RootAt) * kind.Scale, facing);

    /// <param name="place">The giant's place in the world, which the pose is relative to.</param>
    /// <param name="root">Where the root part is in the world.</param>
    /// <param name="arm">An arm that reaches for a point in the world, by the given share.</param>
    internal void Update(float seconds, float speed, Vector3 place, Vector3 root, Quaternion facing, IReadOnlyList<GiantLeg> legs, (GiantArm Arm, Vector3 At, float Share)? arm)
    {
        (Before, Parts) = (Parts, Before);
        _animator.Update(seconds, speed);
        float scale = _kind.Scale;
        var trunk = Matrix4x4.CreateTranslation(-_kind.RootAt) * Matrix4x4.CreateFromQuaternion(facing) * Matrix4x4.CreateTranslation((root - place) / scale);
        for (int i = 0; i < Parts.Length; i++)
            if (_legOf[i] == null) Parts[i] = _animator.Pose[i] * trunk;

        if (arm is var (reaching, at, share) && share > 0) Reach(reaching, (at - place) / scale, share);

        foreach (var leg in legs)
        {
            var kind = leg.Kind;
            int parent = _kind.Model.Parts[kind.Upper].Parent;
            var hip = Vector3.Transform(_kind.Model.Parts[kind.Upper].Pivot, parent >= 0 ? Parts[parent] : trunk);
            // The foot of a sole stays as the ground is, the tip of a bone is the foot.
            var foot = (leg.Foot - place) / scale + new Vector3(0, kind.Ankle, 0);
            var knee = Knee(kind, hip, ref foot, facing, leg.Swivel);
            Put(kind.Upper, hip, kind.Knee - kind.Hip, knee - hip, facing);
            Put(kind.Lower, knee, kind.Foot - kind.Knee, foot - knee, facing);
            if (kind.Sole < 0) continue;
            // In the air the toes hang down a little.
            float droop = leg.Swinging ? MathF.Sin(leg.Progress * MathF.PI) * 0.5f : 0;
            var level = Quaternion.CreateFromYawPitchRoll(MathF.Atan2(Vector3.Transform(Vector3.UnitZ, facing).X, Vector3.Transform(Vector3.UnitZ, facing).Z), droop, 0);
            Parts[kind.Sole] = Matrix4x4.CreateFromQuaternion(level) * Matrix4x4.CreateTranslation(foot);
        }
    }

    /// <summary>Where the knee goes. All points in one space with the axes of the world; <paramref name="foot"/> comes within reach.</summary>
    internal static Vector3 Knee(GiantLegKind leg, Vector3 hip, ref Vector3 foot, Quaternion facing, float swivel, float scale = 1)
    {
        // It bends the way it does in the resting model.
        var straight = Vector3.Normalize(leg.Foot - leg.Hip);
        var bend = leg.Knee - leg.Hip;
        bend -= straight * Vector3.Dot(bend, straight);
        if (bend.LengthSquared() < 1e-3f) bend = Vector3.UnitZ;
        bend = Vector3.Transform(bend, facing);
        if (swivel != 0 && Vector3.DistanceSquared(foot, hip) > 1e-6f)
            bend = Vector3.Transform(bend, Quaternion.CreateFromAxisAngle(Vector3.Normalize(foot - hip), swivel));
        return TwoBones.Joint(hip, ref foot, Vector3.Distance(leg.Hip, leg.Knee) * scale, Vector3.Distance(leg.Knee, leg.Foot) * scale, bend);
    }

    private void Put(int part, Vector3 at, Vector3 rest, Vector3 now, Quaternion facing)
    {
        var turn = Quaternion.Concatenate(facing, TwoBones.Turn(Vector3.Transform(rest, facing), now));
        Parts[part] = Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);
    }

    // Bends an arm so that the hand gets to a point, from the way the clip holds it.
    private void Reach(GiantArm arm, Vector3 at, float share)
    {
        var shoulder = Parts[arm.Upper].Translation;
        var elbow = Parts[arm.Lower].Translation;
        var hand = Vector3.Transform(arm.Hand - arm.Elbow, Parts[arm.Lower]);
        var goal = Vector3.Lerp(hand, at, share);
        var bent = TwoBones.Joint(shoulder, ref goal, Vector3.Distance(arm.Shoulder, arm.Elbow), Vector3.Distance(arm.Elbow, arm.Hand), elbow - (shoulder + hand) / 2);
        Turned(arm.Upper, shoulder, elbow - shoulder, bent - shoulder);
        Turned(arm.Lower, bent, hand - elbow, goal - bent);
        return;

        void Turned(int part, Vector3 to, Vector3 was, Vector3 now)
        {
            var turn = Parts[part] with { Translation = Vector3.Zero };
            Parts[part] = turn * Matrix4x4.CreateFromQuaternion(TwoBones.Turn(was, now)) * Matrix4x4.CreateTranslation(to);
        }
    }

    /// <summary>The pose between two ticks, relative to the place between them.</summary>
    public void Blend(float alpha, Matrix4x4[] into)
    {
        for (int i = 0; i < Parts.Length; i++) into[i] = Matrix4x4.Lerp(Before[i], Parts[i], alpha);
    }

    /// <summary>A capsule around a part, in the world.</summary>
    /// <param name="from">Its ends in the space of the resting model.</param>
    public Capsule Around(int part, Vector3 from, Vector3 to, float radius, Vector3 place)
    {
        var matrix = Matrix4x4.CreateTranslation(-Rest(part)) * Parts[part];
        return new(place + Vector3.Transform(from, matrix) * _kind.Scale, place + Vector3.Transform(to, matrix) * _kind.Scale, radius * _kind.Scale);
    }

    private Vector3 Rest(int part) => part < 0 ? Vector3.Zero : _kind.Model.Parts[part].Pivot + Rest(_kind.Model.Parts[part].Parent);
}
