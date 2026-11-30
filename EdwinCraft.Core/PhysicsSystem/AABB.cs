namespace EdwinCraft.Core.PhysicsSystem;

public struct AABB
{
    public float MinX;
    public float MinY;
    public float MinZ;
    public float MaxX;
    public float MaxY;
    public float MaxZ;

    public bool Intersects(AABB other)
    {
        return (MinX < other.MaxX && MaxX > other.MinX) &&
               (MinY < other.MaxY && MaxY > other.MinY) &&
               (MinZ < other.MaxZ && MaxZ > other.MinZ);
    }
}