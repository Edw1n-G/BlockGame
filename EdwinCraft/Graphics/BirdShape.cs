using System.Numerics;
using EdwinCraft.Core.Common;

namespace EdwinCraft.Graphics;

/// <summary>The triangles of one bird: a spindle for the body, a tail fan and two wings of two segments each.</summary>
public static class BirdShape
{
    private const int Triangles = 8 + 1 + 1 + 2 * 3;
    public const int Vertices = Triangles * 3;

    /// <summary>Half the wingspan in blocks, with the wings stretched out.</summary>
    public const float HalfSpan = Size * (InnerWing + OuterWing);
    /// <summary>Larger than real birds: a flock is mostly seen from 50 blocks away and more.</summary>
    private const float Size = 1.4f;
    private const float InnerWing = 0.42f, OuterWing = 0.58f;

    private static readonly Vector3 Dark = new(0.17f, 0.16f, 0.18f), White = new(0.92f, 0.92f, 0.9f),
        Gray = new(0.6f, 0.63f, 0.67f), Beak = new(0.85f, 0.6f, 0.2f);

    /// <summary>Fills the corners (relative to the bird's position) and their shaded colours.</summary>
    public static void Pose(in BirdFlocks.Bird bird, Span<Vector3> corners, Span<Vector3> colors)
    {
        var forward = bird.Velocity.LengthSquared() > 1e-4f ? Vector3.Normalize(bird.Velocity) : Vector3.UnitX;
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY) is { } side && side.LengthSquared() > 1e-4f ? side : Vector3.UnitZ);
        var up = Vector3.Cross(right, forward);
        var (sin, cos) = MathF.SinCos(bird.Bank);
        (right, up) = (right * cos - up * sin, up * cos + right * sin);

        // The outer wing follows the inner one a little later, which makes the beat look soft. Gliding wings are held slightly up.
        float inner = 0.15f + 0.65f * bird.Beat * MathF.Sin(bird.WingPhase);
        float outer = inner * 0.6f - 0.1f + 0.7f * bird.Beat * MathF.Sin(bird.WingPhase - 0.9f);

        var writer = new Writer(corners, colors, right * (Size * bird.Scale), up * (Size * bird.Scale), forward * (Size * bird.Scale));
        Vector3 body = bird.White ? White : Dark, back = bird.White ? Gray : Dark * 1.25f, tips = bird.White ? Dark : Dark * 0.7f;

        Vector3 nose = new(0, 0.02f, 0.46f), tail = new(0, 0.02f, -0.4f);
        Vector3 top = new(0, 0.1f, 0.08f), bottom = new(0, -0.1f, 0.05f), left = new(-0.1f, 0, 0.06f), rightSide = new(0.1f, 0, 0.06f);
        writer.Triangle(nose, top, rightSide, back); writer.Triangle(nose, left, top, back);
        writer.Triangle(nose, rightSide, bottom, body); writer.Triangle(nose, bottom, left, body);
        writer.Triangle(tail, rightSide, top, back); writer.Triangle(tail, top, left, back);
        writer.Triangle(tail, bottom, rightSide, body); writer.Triangle(tail, left, bottom, body);
        writer.Triangle(new(-0.035f, 0.01f, 0.42f), new(0.035f, 0.01f, 0.42f), new(0, -0.01f, 0.58f), Beak);
        writer.Triangle(new(0, 0.02f, -0.3f), new(-0.14f, 0.02f, -0.62f), new(0.14f, 0.02f, -0.62f), back);

        for (int s = -1; s <= 1; s += 2)
        {
            Vector3 rootFront = new(s * 0.05f, 0.04f, 0.2f), rootBack = new(s * 0.05f, 0.04f, -0.12f);
            var bend = new Vector3(s * (0.05f + MathF.Cos(inner) * InnerWing), 0.04f + MathF.Sin(inner) * InnerWing, 0);
            Vector3 bendFront = bend + new Vector3(0, 0, 0.24f), bendBack = bend + new Vector3(0, 0, -0.08f);
            var tip = bend + new Vector3(s * MathF.Cos(outer) * OuterWing, MathF.Sin(outer) * OuterWing, -0.12f);
            writer.Triangle(rootFront, bendFront, bendBack, back);
            writer.Triangle(rootFront, bendBack, rootBack, back);
            writer.Triangle(bendFront, tip, bendBack, tips);
        }
    }

    private ref struct Writer(Span<Vector3> corners, Span<Vector3> colors, Vector3 right, Vector3 up, Vector3 forward)
    {
        private readonly Span<Vector3> _corners = corners, _colors = colors;
        private int _count;

        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 color)
        {
            Vector3 wa = Place(a), wb = Place(b), wc = Place(c);
            var normal = Vector3.Cross(wb - wa, wc - wa);
            // Sheets are seen from both sides, so both are lit the same.
            float light = normal.LengthSquared() > 1e-12f ? 0.75f + 0.25f * MathF.Abs(Vector3.Dot(Vector3.Normalize(normal), CharacterRenderer.LightDirection)) : 1;
            (_corners[_count], _corners[_count + 1], _corners[_count + 2]) = (wa, wb, wc);
            _colors[_count] = _colors[_count + 1] = _colors[_count + 2] = color * light;
            _count += 3;
        }

        private readonly Vector3 Place(Vector3 p) => right * p.X + up * p.Y + forward * p.Z;
    }
}
