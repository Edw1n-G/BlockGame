using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Graphics;

/// <summary>The triangles of one fish: a slim body of diamond-shaped rings that bends with the tail beat, fins and eyes.</summary>
public static class FishShape
{
    public const int Vertices = (4 + 8 + 8 + 2 + 1 + 2) * 3;
    /// <summary>Length in blocks of a fish of scale 1, from nose to tail fin.</summary>
    public const float Length = 0.85f;
    private const float Nose = 0.48f, Tail = -0.52f; // Along the body, in body lengths.

    private readonly record struct Coat(Vector3 Back, Vector3 Belly, Vector3 Fin);
    private static readonly Coat[] Coats =
    [
        new(new(0.33f, 0.45f, 0.56f), new(0.82f, 0.86f, 0.88f), new(0.45f, 0.55f, 0.62f)), // silver
        new(new(0.95f, 0.45f, 0.14f), new(0.98f, 0.74f, 0.42f), new(0.98f, 0.9f, 0.8f)),   // orange
        new(new(0.32f, 0.4f, 0.2f), new(0.78f, 0.72f, 0.42f), new(0.7f, 0.36f, 0.18f)),    // green with red fins
    ];
    private static readonly Vector3 Eye = new(0.05f, 0.05f, 0.07f);

    /// <summary>Fills the corners (relative to the fish's position) and their shaded colours.</summary>
    public static void Pose(in FishSchools.Fish fish, Span<Vector3> corners, Span<Vector3> colors)
    {
        var forward = fish.Facing;
        var side = Vector3.Cross(forward, Vector3.UnitY);
        var right = side.LengthSquared() > 1e-4f ? Vector3.Normalize(side) : Vector3.UnitZ;
        var up = Vector3.Cross(right, forward);
        float size = Length * fish.Scale;
        var writer = new Writer(corners, colors, right * size, up * size, forward * size, fish.TailPhase);
        var (back, belly, fin) = Coats[fish.Kind % Coats.Length];

        Vector3 nose = new(0, 0, Nose);
        Ring head = new(0.24f, 0.07f, 0.13f), middle = new(-0.06f, 0.06f, 0.14f), root = new(-0.32f, 0.02f, 0.04f);
        for (int s = -1; s <= 1; s += 2)
        {
            writer.Triangle(nose, head.Top, head.Side(s), back);
            writer.Triangle(nose, head.Side(s), head.Bottom, belly);
            writer.Band(head, middle, s, back, belly);
            writer.Band(middle, root, s, back, belly);
            writer.Triangle(new(s * 0.056f, 0.055f, 0.33f), new(s * 0.062f, 0.055f, 0.27f), new(s * 0.05f, 0.09f, 0.3f), Eye);
        }
        writer.Triangle(new(0, 0, -0.29f), new(0, 0.17f, Tail), new(0, 0, -0.44f), fin);
        writer.Triangle(new(0, 0, -0.29f), new(0, 0, -0.44f), new(0, -0.17f, Tail), fin);
        writer.Triangle(new(0, 0.12f, 0.18f), new(0, 0.23f, -0.08f), new(0, 0.11f, -0.12f), fin);
    }

    private readonly record struct Ring(float Along, float HalfWidth, float HalfHeight)
    {
        public Vector3 Top => new(0, HalfHeight, Along);
        public Vector3 Bottom => new(0, -HalfHeight, Along);
        public Vector3 Side(int side) => new(side * HalfWidth, 0, Along);
    }

    private ref struct Writer(Span<Vector3> corners, Span<Vector3> colors, Vector3 right, Vector3 up, Vector3 forward, float phase)
    {
        private readonly Span<Vector3> _corners = corners, _colors = colors;
        private int _count;

        public void Band(Ring front, Ring rear, int side, Vector3 back, Vector3 belly)
        {
            Triangle(front.Top, rear.Top, rear.Side(side), back);
            Triangle(front.Top, rear.Side(side), front.Side(side), back);
            Triangle(front.Side(side), rear.Side(side), rear.Bottom, belly);
            Triangle(front.Side(side), rear.Bottom, front.Bottom, belly);
        }

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 color)
        {
            Vector3 wa = Place(a), wb = Place(b), wc = Place(c);
            var normal = Vector3.Cross(wb - wa, wc - wa);
            // Fins are single sheets seen from both sides, so both are lit the same.
            float light = normal.LengthSquared() > 1e-12f ? 0.75f + 0.25f * MathF.Abs(Vector3.Dot(Vector3.Normalize(normal), CharacterRenderer.LightDirection)) : 1;
            (_corners[_count], _corners[_count + 1], _corners[_count + 2]) = (wa, wb, wc);
            _colors[_count] = _colors[_count + 1] = _colors[_count + 2] = color * light;
            _count += 3;
        }

        private readonly Vector3 Place(Vector3 p)
        {
            // A wave runs from the head, which stays nearly still, to the tail.
            float t = (Nose - p.Z) / (Nose - Tail);
            float bend = 0.13f * t * t * MathF.Sin(phase - 1.8f * t);
            return right * (p.X + bend) + up * p.Y + forward * p.Z;
        }
    }
}
