using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Shows only the right arm of a character model, reaching from a shoulder to a hand position: what the player sees of
/// the own figure in first person. The rest of the mesh shrinks to a point at the shoulder, which lies outside the view.
/// Needs a skinned model with the bones <see cref="UpperPart"/> and <see cref="LowerPart"/>.
/// </summary>
public sealed class FirstPersonArm
{
    public const string UpperPart = "armR", LowerPart = "forearmR";
    // The palm lies this far along the way from the elbow to the finger tips.
    private const float PalmFraction = 0.8f;

    private readonly CharacterModel _model;
    private readonly int _upper, _lower;
    // Part space keeps the model's axes, so each bone's direction comes from the rest pose. In part space: +Y along the
    // bone, +Z to the back of the elbow.
    private readonly Matrix4x4 _upperToBone, _lowerToBone;
    private readonly float _upperLength, _lowerLength;

    /// <summary>One matrix per part, for drawing the model at the origin; filled by <see cref="Update"/>.</summary>
    public Matrix4x4[] Pose { get; }

    /// <summary>The arm of <paramref name="model"/>, or null when it has none that fits.</summary>
    public static FirstPersonArm? Of(CharacterModel model) =>
        model.Skin != null && model.PartIndex(UpperPart) >= 0 && model.PartIndex(LowerPart) >= 0 ? new(model) : null;

    private FirstPersonArm(CharacterModel model)
    {
        _model = model;
        _upper = model.PartIndex(UpperPart);
        _lower = model.PartIndex(LowerPart);
        Pose = new Matrix4x4[model.Parts.Count];
        Vector3 shoulder = -model.InverseRest[_upper].Translation, elbow = -model.InverseRest[_lower].Translation;
        var tip = TipOf(model, _lower);
        _upperLength = Vector3.Distance(shoulder, elbow) * model.Scale;
        _lowerLength = tip.Length() * PalmFraction * model.Scale;
        Matrix4x4.Invert(Frame(Vector3.Normalize(elbow - shoulder), -Vector3.UnitZ), out _upperToBone);
        Matrix4x4.Invert(Frame(Vector3.Normalize(tip), -Vector3.UnitZ), out _lowerToBone);
    }

    /// <summary>The part the right hand belongs to: the forearm, or the whole arm of figures without elbows; -1 for none.</summary>
    public static int HandPartOf(CharacterModel model) => model.PartIndex(LowerPart) is >= 0 and var forearm ? forearm : model.PartIndex(UpperPart);

    /// <summary>The right palm of <paramref name="model"/> in the space of <see cref="HandPartOf"/> at rest, in model units; null without an arm that fits.</summary>
    public static Vector3? PalmOf(CharacterModel model) =>
        model.Skin != null && HandPartOf(model) is >= 0 and var part ? TipOf(model, part) * PalmFraction : null;

    // The hand has no bone of its own: its tip is the arm's farthest vertex, counted from the joint.
    private static Vector3 TipOf(CharacterModel model, int lower)
    {
        var tip = Vector3.Zero;
        var elbow = -model.InverseRest[lower].Translation;
        float[] mesh = CharacterMesh.Build(model);
        for (int v = 0; v < mesh.Length; v += CharacterMesh.Stride)
        {
            if ((int)mesh[v + 11] != lower || mesh[v + 15] < 0.6f) continue;
            var p = new Vector3(mesh[v], mesh[v + 1], mesh[v + 2]) - elbow;
            if (p.LengthSquared() > tip.LengthSquared()) tip = p;
        }
        return tip;
    }

    /// <summary>
    /// Fills <see cref="Pose"/> so that the arm goes from <paramref name="shoulder"/> to <paramref name="hand"/> with the
    /// elbow towards <paramref name="elbowSide"/>, then moves it by <paramref name="motion"/>. Positions are in blocks;
    /// a hand out of reach is reached for.
    /// </summary>
    public void Update(Vector3 shoulder, Vector3 hand, Vector3 elbowSide, Matrix4x4 motion)
    {
        float a = _upperLength, b = _lowerLength;
        var reach = hand - shoulder;
        var forward = Vector3.Normalize(reach);
        float distance = Math.Clamp(reach.Length(), MathF.Abs(a - b) + 1e-3f, a + b - 1e-3f);
        // The elbow of the triangle with sides a, b and distance.
        float along = (a * a - b * b + distance * distance) / (2 * distance);
        var side = Vector3.Normalize(elbowSide - forward * Vector3.Dot(elbowSide, forward));
        var elbow = shoulder + forward * along + side * MathF.Sqrt(MathF.Max(0, a * a - along * along));
        var palm = shoulder + forward * distance;

        // Drawing scales the model afterwards, so the translations are divided by the scale here.
        var toModel = motion * Matrix4x4.CreateScale(1 / _model.Scale);
        Array.Fill(Pose, Matrix4x4.CreateScale(0) * Matrix4x4.CreateTranslation(shoulder) * toModel);
        Pose[_upper] = _upperToBone * Bone(shoulder, elbow);
        Pose[_lower] = _lowerToBone * Bone(elbow, palm);

        Matrix4x4 Bone(Vector3 from, Vector3 to) => Matrix4x4.CreateScale(_model.Scale)
            * Frame(Vector3.Normalize(to - from), side) * Matrix4x4.CreateTranslation(from) * toModel;
    }

    // Rotation that turns +Y to `along` and +Z as far as possible to `back`.
    private static Matrix4x4 Frame(Vector3 along, Vector3 back)
    {
        var x = Vector3.Normalize(Vector3.Cross(along, back));
        var z = Vector3.Cross(x, along);
        return new Matrix4x4(x.X, x.Y, x.Z, 0, along.X, along.Y, along.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
    }
}
