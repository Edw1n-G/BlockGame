using System.Numerics;

namespace EdwinCraft.Core.Characters;

/// <summary>
/// Keeps characters out of each other: whoever overlaps a neighbour or the player is pushed gently to the side. A push
/// rather than a collision, so nobody gets stuck between others and the player can always walk through a herd.
/// </summary>
public static class Crowding
{
    /// <summary>Fastest push, in blocks per second, and push speed per block of overlap.</summary>
    public const float MaxSpeed = 1.5f, SpeedPerOverlap = 5f;

    /// <summary>Sets <see cref="Npc.Crowd"/> of every NPC for the next step.</summary>
    /// <param name="players">Feet of the players, who push too but are never pushed.</param>
    public static void Update(IReadOnlyList<Npc> npcs, params IReadOnlyList<Vector3> players)
    {
        foreach (var npc in npcs) npc.Crowd = Vector2.Zero;
        for (int i = 0; i < npcs.Count; i++)
        {
            var a = npcs[i];
            foreach (var player in players) a.Crowd += Push(a.Body.Position, a.Yaw, a.Animator.Model.Body, player, 0, CharacterBody.Person);
            for (int j = i + 1; j < npcs.Count; j++)
            {
                var b = npcs[j];
                var push = Push(a.Body.Position, a.Yaw, a.Animator.Model.Body, b.Body.Position, b.Yaw, b.Animator.Model.Body);
                a.Crowd += push;
                b.Crowd -= push;
            }
        }
        foreach (var npc in npcs)
            if (npc.Crowd.Length() > MaxSpeed) npc.Crowd = Vector2.Normalize(npc.Crowd) * MaxSpeed;
    }

    /// <summary>Velocity that moves body A away from body B; zero when they do not overlap.</summary>
    internal static Vector2 Push(Vector3 feetA, float yawA, CharacterBody a, Vector3 feetB, float yawB, CharacterBody b)
    {
        if (feetA.Y >= feetB.Y + b.Height || feetB.Y >= feetA.Y + a.Height) return Vector2.Zero;
        // Seen from A's feet, so that far from the origin no precision is lost.
        var centreB = new Vector2(feetB.X - feetA.X, feetB.Z - feetA.Z);
        float apart = (a.Width + b.Width) / 2;
        float reach = MathF.Max(a.Front, a.Back) + MathF.Max(b.Front, b.Back) + apart;
        if (centreB.LengthSquared() > reach * reach) return Vector2.Zero;

        // Each body is a line from tail to nose with half its width around it. Going back and forth between the nearest
        // points of two lines soon ends at the closest pair.
        var (tailA, noseA) = Spine(a, yawA, Vector2.Zero);
        var (tailB, noseB) = Spine(b, yawB, centreB);
        Vector2 onA = Vector2.Zero, onB = centreB;
        for (int i = 0; i < 8; i++)
        {
            onA = Nearest(tailA, noseA, onB);
            onB = Nearest(tailB, noseB, onA);
        }
        var away = onA - onB;
        float distance = away.Length();
        if (distance >= apart) return Vector2.Zero;
        // Crossed spines have no direction between them: use the centres, and for the same spot any fixed direction.
        if (distance < 1e-3f) away = centreB.LengthSquared() > 1e-6f ? -centreB : Vector2.UnitX;
        return Vector2.Normalize(away) * MathF.Min((apart - distance) * SpeedPerOverlap, MaxSpeed);
    }

    private static (Vector2 Tail, Vector2 Nose) Spine(CharacterBody body, float yaw, Vector2 centre)
    {
        var forward = new Vector2(MathF.Sin(yaw), MathF.Cos(yaw));
        return (centre - forward * MathF.Max(0, body.Back - body.Width / 2), centre + forward * MathF.Max(0, body.Front - body.Width / 2));
    }

    private static Vector2 Nearest(Vector2 from, Vector2 to, Vector2 point)
    {
        var line = to - from;
        float length = line.LengthSquared();
        return length < 1e-8f ? from : from + line * Math.Clamp(Vector2.Dot(point - from, line) / length, 0, 1);
    }
}
